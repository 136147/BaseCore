using BaseCore;
using BaseCore.DBCore.Model;
using Furion.FriendlyException;
using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 个人设置服务（每个账号每租户一行）
/// </summary>
/// <remarks>
/// <para>
/// 与「个人信息」（<c>UiProfileController</c>，改 SYS_USER 本体）分工：
/// 这里只写 <c>SYS_USER_SETTING</c>，字段全是**使用偏好**，不碰账号资料、角色、数据范围。
/// </para>
/// <para>
/// 定位行只用令牌里的用户 ID（<c>HttpContextHelper.UserId</c>），请求体里没有"改谁"的字段——
/// 因为整类接口登记在 <c>JwtHandler.SelfServiceControllers</c> 里免权限码，
/// 一旦允许传 UserId 就等于任何登录用户都能改别人的设置。
/// </para>
/// <para>
/// 取值一律做白名单校验再落库：主题色/语言/日期格式这些是前端直接拼进 CSS 与格式化函数的，
/// 存进库里的野值会在页面上表现为样式丢失或格式化异常，且很难回溯是谁写进去的。
/// </para>
/// </remarks>
public class SysUserSettingService(ISqlSugarClient Db) : ISysUserSettingService, ITransient
{
    /// <summary>主题色白名单（对应 Admin 端的主题变量）</summary>
    private static readonly string[] ThemeColors = ["teal", "blue", "indigo", "green", "graphite"];

    /// <summary>明暗模式白名单</summary>
    private static readonly string[] ThemeModes = ["light", "dark", "auto"];

    /// <summary>界面密度白名单</summary>
    private static readonly string[] Densities = ["comfortable", "compact"];

    /// <summary>分页档位白名单（15 是列表组件的默认档，必须允许）</summary>
    private static readonly int[] PageSizes = [10, 15, 20, 50, 100];

    /// <summary>未设置时使用的默认每页条数（与列表组件的默认档 15 区分：默认仍是 20）</summary>
    private const int DefaultPageSize = 20;

    /// <summary>语言白名单</summary>
    private static readonly string[] Languages = ["zh-CN", "en-US"];

    /// <summary>日期格式白名单（.NET 格式串，前端按同一串格式化）</summary>
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy/MM/dd", "yyyy年MM月dd日", "MM-dd-yyyy"];

    /// <inheritdoc />
    public async Task<SysUserSettingOutDto> GetMineAsync()
    {
        var userId = RequireUserId();
        var tenantId = CurrentTenantId();

        var row = await Db.Queryable<SysUserSetting>()
            .Where(x => x.UserId == userId && x.TenantId == tenantId)
            .FirstAsync();

        return row is null ? BuildDefault(userId, tenantId) : ToOut(row);
    }

    /// <inheritdoc />
    public async Task<SysUserSettingOutDto> SaveMineAsync(SysUserSettingSaveDto data)
    {
        if (data is null)
        {
            throw Oops.Err(400, "请求内容不能为空");
        }

        var userId = RequireUserId();
        var tenantId = CurrentTenantId();

        var normalized = Normalize(data);
        var extJson = (data.ExtJson ?? string.Empty).Trim();

        if (extJson.Length > 4000)
        {
            throw Oops.Err(400, "扩展偏好最多 4000 个字符");
        }

        var now = DateTime.Now;
        var exists = await Db.Queryable<SysUserSetting>()
            .Where(x => x.UserId == userId && x.TenantId == tenantId)
            .FirstAsync();

        if (exists is null)
        {
            var row = new SysUserSetting
            {
                Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                TenantId = tenantId,
                UserId = userId,
                CreatedId = userId,
                CreatedTime = now
            };

            Copy(normalized, row);
            row.ExtJson = extJson.Length == 0 ? null : extJson;

            await Db.Insertable(row).ExecuteCommandAsync();

            return ToOut(row);
        }

        Copy(normalized, exists);
        exists.ExtJson = extJson.Length == 0 ? null : extJson;
        exists.UpdatedId = userId;
        exists.UpdatedTime = now;

        await Db.Updateable(exists).ExecuteCommandAsync();

        return ToOut(exists);
    }

    /// <inheritdoc />
    public async Task<SysUserSettingOutDto> ResetMineAsync()
    {
        var userId = RequireUserId();
        var tenantId = CurrentTenantId();

        // 物理删除而不是软删：个人设置没有留痕价值，一行偏好不需要占着唯一索引
        await Db.Deleteable<SysUserSetting>()
            .Where(x => x.UserId == userId && x.TenantId == tenantId)
            .ExecuteCommandAsync();

        return BuildDefault(userId, tenantId);
    }

    /// <inheritdoc />
    public async Task<SysUserSettingOptionsDto> GetOptionsAsync()
    {
        var homePaths = new List<SettingOptionDto>
        {
            new() { Value = "/admin/home", Label = "工作台" }
        };

        // 默认首页候选取当前用户可见的菜单（Type=菜单且有 Path），避免让人手打一个不存在的路径
        var menus = await Db.Queryable<SysMenu>()
            .Where(x => x.Type == SysMenuEnum.Menu && x.IsVisible != false)
            .OrderBy(x => x.OrderNo)
            .Select(x => new SettingOptionDto { Value = x.Path, Label = x.Name })
            .ToListAsync();

        foreach (var menu in menus)
        {
            if (string.IsNullOrWhiteSpace(menu.Value) || menu.Value.Equals("/admin/home", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            homePaths.Add(menu);
        }

        return new SysUserSettingOptionsDto
        {
            ThemeColors =
            [
                new() { Value = "teal", Label = "青碧（默认）" },
                new() { Value = "blue", Label = "湛蓝" },
                new() { Value = "indigo", Label = "靛青" },
                new() { Value = "green", Label = "竹绿" },
                new() { Value = "graphite", Label = "石墨" }
            ],
            ThemeModes =
            [
                new() { Value = "light", Label = "浅色" },
                new() { Value = "dark", Label = "深色" },
                new() { Value = "auto", Label = "跟随系统" }
            ],
            Densities =
            [
                new() { Value = "comfortable", Label = "宽松（默认）" },
                new() { Value = "compact", Label = "紧凑（一屏更多行）" }
            ],
            PageSizes = [.. PageSizes],
            Languages =
            [
                new() { Value = "zh-CN", Label = "简体中文" },
                new() { Value = "en-US", Label = "English" }
            ],
            DateFormats =
            [
                new() { Value = "yyyy-MM-dd", Label = "2026-11-20" },
                new() { Value = "yyyy/MM/dd", Label = "2026/11/20" },
                new() { Value = "yyyy年MM月dd日", Label = "2026年11月20日" },
                new() { Value = "MM-dd-yyyy", Label = "11-20-2026" }
            ],
            HomePaths = [.. homePaths.DistinctBy(x => x.Value)]
        };
    }

    /// <summary>把必填项与取值范围校验后返回一份干净副本</summary>
    private static SysUserSetting Normalize(SysUserSettingSaveDto data)
    {
        var themeColor = Pick(data.ThemeColor, ThemeColors, "主题色");
        var themeMode = Pick(data.ThemeMode, ThemeModes, "明暗模式");
        var density = Pick(data.Density, Densities, "界面密度");
        var language = Pick(data.Language, Languages, "界面语言");
        var dateFormat = Pick(data.DateFormat, DateFormats, "日期格式");

        if (!PageSizes.Contains(data.PageSize))
        {
            throw Oops.Err(400, $"每页条数只能是 {string.Join(" / ", PageSizes)}");
        }

        if (data.DecimalDigits is < 0 or > 4)
        {
            throw Oops.Err(400, "小数位只能是 0 ~ 4");
        }

        if (data.AutoLockMinutes is < 0 or > 240)
        {
            throw Oops.Err(400, "自动锁屏时间只能是 0 ~ 240 分钟（0 表示不锁屏）");
        }

        var homePath = (data.HomePath ?? string.Empty).Trim();
        if (homePath.Length > 0)
        {
            if (!homePath.StartsWith('/') || homePath.StartsWith("//", StringComparison.Ordinal) || homePath.Contains("..", StringComparison.Ordinal))
            {
                throw Oops.Err(400, "默认首页必须是站内路径，例如 /admin/home");
            }

            if (homePath.Length > 200)
            {
                throw Oops.Err(400, "默认首页最多 200 个字符");
            }
        }

        var quietFrom = NormalizeClock(data.QuietFrom, "免打扰开始时间");
        var quietTo = NormalizeClock(data.QuietTo, "免打扰结束时间");

        if (quietFrom.Length > 0 ^ quietTo.Length > 0)
        {
            throw Oops.Err(400, "免打扰需要同时填写开始与结束时间");
        }

        return new SysUserSetting
        {
            ThemeColor = themeColor,
            ThemeMode = themeMode,
            Density = density,
            NavCollapsed = data.NavCollapsed,
            HomePath = homePath.Length == 0 ? null : homePath,
            PageSize = data.PageSize,
            Language = language,
            DateFormat = dateFormat,
            DecimalDigits = data.DecimalDigits,
            NotifyMessage = data.NotifyMessage,
            NotifyTodo = data.NotifyTodo,
            NotifyDesktop = data.NotifyDesktop,
            NotifySound = data.NotifySound,
            QuietFrom = quietFrom.Length == 0 ? null : quietFrom,
            QuietTo = quietTo.Length == 0 ? null : quietTo,
            AutoLockMinutes = data.AutoLockMinutes,
            NotifyLogin = data.NotifyLogin
        };
    }

    private static void Copy(SysUserSetting source, SysUserSetting target)
    {
        target.ThemeColor = source.ThemeColor;
        target.ThemeMode = source.ThemeMode;
        target.Density = source.Density;
        target.NavCollapsed = source.NavCollapsed;
        target.HomePath = source.HomePath;
        target.PageSize = source.PageSize;
        target.Language = source.Language;
        target.DateFormat = source.DateFormat;
        target.DecimalDigits = source.DecimalDigits;
        target.NotifyMessage = source.NotifyMessage;
        target.NotifyTodo = source.NotifyTodo;
        target.NotifyDesktop = source.NotifyDesktop;
        target.NotifySound = source.NotifySound;
        target.QuietFrom = source.QuietFrom;
        target.QuietTo = source.QuietTo;
        target.AutoLockMinutes = source.AutoLockMinutes;
        target.NotifyLogin = source.NotifyLogin;
    }

    private static string Pick(string? value, string[] allowed, string label)
    {
        var normalized = (value ?? string.Empty).Trim();

        if (normalized.Length == 0)
        {
            return allowed[0];
        }

        var match = allowed.FirstOrDefault(x => x.Equals(normalized, StringComparison.OrdinalIgnoreCase));

        return match ?? throw Oops.Err(400, $"{label}取值不合法：{normalized}");
    }

    /// <summary>HH:mm 校验并补零；空串表示不设置</summary>
    private static string NormalizeClock(string? value, string label)
    {
        var normalized = (value ?? string.Empty).Trim();

        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var parts = normalized.Split(':');

        if (parts.Length != 2
            || !int.TryParse(parts[0], out var hour) || hour is < 0 or > 23
            || !int.TryParse(parts[1], out var minute) || minute is < 0 or > 59)
        {
            throw Oops.Err(400, $"{label}格式应为 HH:mm");
        }

        return $"{hour:D2}:{minute:D2}";
    }

    private static SysUserSettingOutDto BuildDefault(decimal userId, string tenantId) => new()
    {
        UserId = userId,
        TenantId = tenantId,
        ThemeColor = ThemeColors[0],
        ThemeMode = "light",
        Density = "comfortable",
        PageSize = DefaultPageSize,
        Language = Languages[0],
        DateFormat = DateFormats[0],
        DecimalDigits = 2,
        NotifyMessage = true,
        NotifyTodo = true,
        NotifyDesktop = false,
        NotifySound = false,
        AutoLockMinutes = 0,
        NotifyLogin = true
    };

    private static SysUserSettingOutDto ToOut(SysUserSetting row)
    {
        var dto = new SysUserSettingOutDto();
        Copy(row, dto);
        dto.Id = row.Id;
        dto.UserId = row.UserId;
        dto.TenantId = row.TenantId;
        dto.ExtJson = row.ExtJson;
        dto.CreatedId = row.CreatedId;
        dto.CreatedTime = row.CreatedTime;
        dto.UpdatedId = row.UpdatedId;
        dto.UpdatedTime = row.UpdatedTime;
        return dto;
    }

    private static decimal RequireUserId()
    {
        // HttpContextHelper.UserId 是非空 decimal（未登录时为 0），这里统一转成"未登录"异常
        var userId = HttpContextHelper.UserId;

        return userId <= 0
            ? throw Oops.Err(401, "登录已失效，请重新登录")
            : userId;
    }

    /// <summary>当前租户编码；平台管理员按空串落行（与租户数据同一套过滤语义）</summary>
    private static string CurrentTenantId()
    {
        if (HttpContextHelper.IsPlatformUser)
        {
            return string.Empty;
        }

        return (HttpContextHelper.TenantId ?? string.Empty).Trim();
    }
}

/// <summary>
/// 个人设置服务接口
/// </summary>
public interface ISysUserSettingService
{
    /// <summary>读取当前登录用户的个人设置（没有则返回默认值，不落库）</summary>
    Task<SysUserSettingOutDto> GetMineAsync();

    /// <summary>保存当前登录用户的个人设置（无行则新建）</summary>
    Task<SysUserSettingOutDto> SaveMineAsync(SysUserSettingSaveDto data);

    /// <summary>恢复默认：删除自己那一行偏好</summary>
    Task<SysUserSettingOutDto> ResetMineAsync();

    /// <summary>可选项（主题色/密度/分页/语言/日期格式/默认首页候选）</summary>
    Task<SysUserSettingOptionsDto> GetOptionsAsync();
}
