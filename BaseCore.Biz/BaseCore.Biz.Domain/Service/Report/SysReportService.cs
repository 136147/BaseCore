using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表服务：报表定义增删改查 + 运行（M1 只做「数据集 + 参数」的运行闭环，页面与发布在 M2）
/// </summary>
public class SysReportService
    : BaseServiceT<SysReport, SysReportSaveDto, SysReportOutDto, SysReportSearchDto>, ISysReportService
{
    /// <summary>编码/名称上限，与 BaseCode 的列宽一致</summary>
    private const int MaxCodeLength = 20;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly IReportRunner _runner;
    private readonly LoginCacheService _loginCache;

    /// <summary>
    /// 构造函数
    /// </summary>
    public SysReportService(IReportRunner runner, LoginCacheService loginCache)
    {
        _runner = runner;
        _loginCache = loginCache;
    }

    /// <summary>主数据不做组织数据范围过滤</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 新增前：规范化 + 数据集存在性校验
    /// </summary>
    protected override async Task<(bool, string)> AddCheckBefore(SysReportSaveDto data)
    {
        var error = await NormalizeAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == code)
            .AnyAsync();
        if (alive)
        {
            return (false, $"报表编码 {code} 已存在！");
        }

        var removed = await Db.Queryable<SysReport>()
            .WithTenant()
            .Where(x => x.Code == code && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            CopyTo(removed, data);
            removed.IsDeleted = false;
            if (string.IsNullOrWhiteSpace(removed.TenantId))
            {
                removed.TenantId = HttpContextHelper.TenantId;
            }

            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"报表编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// 修改前：先补齐未提交的字段（设计器只提交 id + canvasDef + layoutMode），再规范化并查重
    /// </summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysReportSaveDto data)
    {
        var current = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .FirstAsync();
        if (current is null)
        {
            return (false, "报表不存在，或者不属于当前租户。");
        }

        // 局部提交（例如画布设计器只保存 CanvasDef）时，用库里的值补齐必填项，
        // 否则 NormalizeAsync 会因为 Code/DatasetId 为空而整条拒绝。
        if (string.IsNullOrWhiteSpace(data.Code))
        {
            data.Code = current.Code;
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            data.Name = current.Name;
        }

        if (data.DatasetId <= 0)
        {
            data.DatasetId = current.DatasetId;
        }

        if (data.PageSize <= 0)
        {
            data.PageSize = current.PageSize;
        }

        if (string.IsNullOrWhiteSpace(data.Category))
        {
            data.Category = current.Category;
        }

        if (string.IsNullOrWhiteSpace(data.PaperSize))
        {
            data.PaperSize = current.PaperSize;
        }

        if (string.IsNullOrWhiteSpace(data.Orientation))
        {
            data.Orientation = current.Orientation;
        }

        if (string.IsNullOrWhiteSpace(data.ParamDef))
        {
            data.ParamDef = current.ParamDef;
        }

        // 背景定义只有 null 才算「本次没提交」——空串是显式清空（恢复默认背景），不能拿库里的值把清空顶回来
        if (data.BackgroundDef is null)
        {
            data.BackgroundDef = current.BackgroundDef;
        }

        var error = await NormalizeAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var currentCode = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == data.Code)
            .AnyAsync();

        return duplicated ? (false, $"报表编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    /// <summary>
    /// 删除前：已发布的报表要先撤销发布
    /// </summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var published = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => ids.Contains(x.Id) && x.MenuId != null && x.MenuId > 0)
            .Select(x => x.Name)
            .Take(3)
            .ToListAsync();

        return published.Count > 0
            ? (false, $"报表已发布到菜单（{string.Join("、", published)}），请先撤销发布再删除。")
            : (true, string.Empty);
    }

    /// <summary>
    /// 分页：带上数据集名称，并支持类别/布局方式筛选
    /// </summary>
    public override async Task<PagedRes<SysReportOutDto>> GetPageListAsync(SysReportSearchDto data, bool withTenant = true)
    {
        data ??= new SysReportSearchDto();

        // 快捷模糊框那条条件没有真实列名，先摘出来自己拼「编码 OR 名称」——
        // 直接丢给 .Where(data) 只会按它带的 filedName（name）做单列模糊，界面提示却是「编码 / 名称」。
        var keyword = data.TakeKeywordParam();

        var query = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<SysReport>().NotDel(), withTenant))
            .Where(data)
            .WhereIF(!string.IsNullOrWhiteSpace(keyword),
                x => (x.Code != null && x.Code.Contains(keyword!)) || (x.Name != null && x.Name.Contains(keyword!)))
            .WhereIF(!string.IsNullOrWhiteSpace(data.Category), x => x.Category == data.Category)
            .WhereIF(data.LayoutMode is not null, x => x.LayoutMode == data.LayoutMode);

        var result = await query
            .Select(x => new SysReportOutDto { Id = x.Id }, true)
            .ToPageListAsync(data);

        await FillDatasetNamesAsync(result.Datas);
        return result;
    }

    /// <summary>
    /// 详情：带上数据集名称
    /// </summary>
    public override async Task<SysReportOutDto> GetByIdAsync(decimal id)
    {
        var result = await base.GetByIdAsync(id);
        if (result is not null)
        {
            await FillDatasetNamesAsync([result]);
        }

        return result;
    }

    /// <summary>
    /// 运行报表（当前租户 / 平台自己的数据；跨租户走 <paramref name="allowCrossTenant"/> 入口）
    /// </summary>
    public async Task<ReportRunResult> RunAsync(decimal reportId, ReportRunRequest request, bool allowCrossTenant)
    {
        var report = await Db.Queryable<SysReport>()
            .WithTenant()
            .Where(x => x.Id == reportId)
            .FirstAsync();

        if (report is null)
        {
            return Fail("报表不存在，或者不属于当前租户。");
        }

        var dataset = await Db.Queryable<SysReportDataset>()
            .WithTenant()
            .Where(x => x.Id == report.DatasetId)
            .FirstAsync();

        if (dataset is null)
        {
            return Fail("报表引用的数据集不存在。");
        }

        if (!dataset.IsEnabled)
        {
            return Fail($"数据集「{dataset.Name}」已停用。");
        }

        if (allowCrossTenant)
        {
            if (!HttpContextHelper.IsPlatformUser)
            {
                return Fail("只有平台管理员可以执行跨租户报表。");
            }

            if (!report.CrossTenant || !dataset.CrossTenant)
            {
                return Fail("该报表没有开启跨租户汇总。");
            }

            var tenantError = await ValidateTenantsAsync(request.TenantIds);
            if (tenantError is not null)
            {
                return Fail(tenantError);
            }
        }
        else
        {
            request.TenantIds = null;
        }

        request.ReportId = reportId;
        request.DatasetId = dataset.Id;

        // 行级/列级权限：规则只能在取回数据后按当前用户过滤，所以有规则时先按全量取（All=true），
        // 过滤完再按调用方原来的分页参数切页，Total 用过滤后的行数——否则「先分页再过滤」会让
        // 每页行数变少、总数也不对。没配规则时完全走原路径，不多一次内存过滤。
        var hasScope = ReportScope.HasScope(report);
        var wantAll = request.All;
        var pageIndex = request.PageIndex;
        var pageSize = request.PageSize;
        if (hasScope)
        {
            request.All = true;
        }

        var context = ReportRunContextFactory.Create(allowCrossTenant, request.TenantIds);
        var result = await _runner.ExecuteAsync(dataset, request, context);
        if (!hasScope || !result.Ok)
        {
            ApplyColumnDefs(result, report);
            return result;
        }

        // 权限码来自登录缓存（令牌里只有 PermissionIds）；拿不到缓存时按「没有任何权限码」处理，
        // 列规则会隐藏、行规则 fail-closed，宁可看不到也不越权。
        var cache = await _loginCache.GetLoginCacheAsync<LoginCacheDto>();
        var codes = new HashSet<string>(cache?.PermissionCodes ?? [], StringComparer.OrdinalIgnoreCase);
        ReportScope.Apply(result, report, cache?.IsSuperAdmin == true, codes, request.Params ?? [], context);
        ApplyScopePaging(result, wantAll, pageIndex, pageSize);
        ApplyColumnDefs(result, report);
        return result;
    }

    /// <summary>
    /// 以「分享链接的归属租户」运行报表（匿名大屏用）
    /// </summary>
    /// <remarks>
    /// <para>走这里的前提是调用方已经用分享令牌解析出报表 Id 与租户：令牌本身只认报表 Id，
    /// **不要**把这个方法暴露成「前端传 reportId 就能跑」的匿名接口。</para>
    /// <para>口径：分享出去的是「这块屏幕该显示的东西」。行级规则里凡是按<b>登录用户</b>取值的
    /// （<c>userId</c> / <c>account</c>），匿名请求判定不出来——按 id=0 比会把表清空，直接跳过等于把
    /// 「只看自己」的报表整表公开，两种都不可接受，所以这类报表**不允许生成分享链接**
    /// （在 <c>SysReportShareService.EnsureAsync</c> 就拦住）。<b>常量/参数</b>规则照常套用，
    /// 列级规则按「没有任何权限码」处理（受权限码约束的列在分享页隐藏），数据范围仍由租户 + 数据集 SQL 决定。</para>
    /// </remarks>
    /// <param name="reportId">报表主键</param>
    /// <param name="tenantId">分享记录的归属租户</param>
    /// <param name="request">运行参数</param>
    public async Task<ReportRunResult> RunSharedAsync(decimal reportId, string? tenantId, ReportRunRequest request)
    {
        var tenant = (tenantId ?? string.Empty).Trim();
        if (tenant.Length == 0)
        {
            return Fail("分享链接没有归属租户。");
        }

        // 匿名请求没有租户 claim，WithTenant() 此时不拼条件（= 不过滤），所以这里显式带租户条件；
        // IgnoreAllFilters 是为了不被全局过滤器干扰，软删条件自己写。
        var report = await Db.Queryable<SysReport>()
            .IgnoreAllFilters()
            .Where(x => x.Id == reportId && x.TenantId == tenant && !x.IsDeleted)
            .FirstAsync();

        if (report is null)
        {
            return Fail("报表不存在或已删除。");
        }

        var dataset = await Db.Queryable<SysReportDataset>()
            .IgnoreAllFilters()
            .Where(x => x.Id == report.DatasetId && x.TenantId == tenant && !x.IsDeleted)
            .FirstAsync();

        if (dataset is null)
        {
            return Fail("报表引用的数据集不存在。");
        }

        if (!dataset.IsEnabled)
        {
            return Fail($"数据集「{dataset.Name}」已停用。");
        }

        // 按登录用户取值的行规则（userId / account）在匿名场景判定不出来：宁可不让分享，也不公开整表。
        if (ReportScope.HasIdentityRowRule(report))
        {
            return Fail("该报表的行级权限规则按登录用户过滤（userId/account），匿名分享会失去过滤依据；"
                        + "请改用常量或参数规则后再分享。");
        }

        request ??= new ReportRunRequest();
        request.TenantIds = null;
        request.ReportId = reportId;
        request.DatasetId = dataset.Id;

        // 有权限规则时先按全量取，套完规则再切页（与登录态那条路径同一个理由：先分页再过滤会让每页行数变少、总数不对）
        var hasScope = ReportScope.HasScope(report);
        var wantAll = request.All;
        var pageIndex = request.PageIndex;
        var pageSize = request.PageSize;
        if (hasScope)
        {
            request.All = true;
        }

        var context = ReportRunContextFactory.CreateForTenant(tenant);
        var result = await _runner.ExecuteAsync(dataset, request, context);
        if (hasScope && result.Ok)
        {
            // 常量/参数规则照常套用；列级规则按「无任何权限码」处理（受码约束的列隐藏）
            ReportScope.ApplyAnonymous(result, report, request.Params ?? [], context);
            ApplyScopePaging(result, wantAll, pageIndex, pageSize);
        }

        ApplyColumnDefs(result, report);
        return result;
    }

    /// <summary>
    /// 权限过滤后的重新分页：过滤前是「全量」，过滤后 Total 必须改成过滤后的行数
    /// </summary>
    private static void ApplyScopePaging(ReportRunResult result, bool all, int pageIndex, int pageSize)
    {
        result.Total = result.Rows.Count;
        if (all)
        {
            result.PageIndex = 1;
            result.PageSize = result.Rows.Count;
            return;
        }

        var size = pageSize <= 0 ? 50 : Math.Clamp(pageSize, 1, 5000);
        var page = Math.Max(1, pageIndex);
        result.PageIndex = page;
        result.PageSize = size;
        result.Rows = result.Rows.Skip((page - 1) * size).Take(size).ToList();
    }

    /// <summary>
    /// 发布报表到菜单：租户侧写 SYS_MENU、平台侧写 PLAT_MENU（Type=Tab，路径 /report/view/{Code}）。
    /// </summary>
    /// <remarks>
    /// 菜单行只承载「入口」，按钮权限码仍走 sys_report:*；页签授权由种子（存量租户超管）或角色授权决定。
    /// 同编码重复发布会复用已有菜单行（顺便校正路径），不会插出第二行。
    /// </remarks>
    public async Task<(bool Ok, string Message)> PublishAsync(
        decimal reportId,
        decimal? parentMenuId = null,
        string? menuName = null,
        string? icon = null)
    {
        var report = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == reportId)
            .FirstAsync();
        if (report is null)
        {
            return (false, "报表不存在，或者不属于当前租户。");
        }

        if (report.MenuId is > 0)
        {
            return (false, "该报表已发布到菜单，无需重复发布。");
        }

        var code = report.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            return (false, "报表编码为空，无法生成菜单。");
        }

        var menuCode = "report_" + code;
        if (menuCode.Length > 50)
        {
            return (false, "报表编码过长，无法生成菜单编号（上限 50）。");
        }

        var isPlatform = HttpContextHelper.IsPlatformUser;
        var displayName = string.IsNullOrWhiteSpace(menuName) ? report.Name : menuName;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = code;
        }
        var menuNameFinal = displayName!.Trim();
        if (menuNameFinal.Length > 20)
        {
            menuNameFinal = menuNameFinal[..20];
        }

        var menuIcon = string.IsNullOrWhiteSpace(icon) ? "fa-solid fa-chart-line" : icon!.Trim();
        if (menuIcon.Length > 50)
        {
            menuIcon = "fa-solid fa-chart-line";
        }

        var path = (isPlatform ? "/plat/report/view/" : "/report/view/") + code;
        decimal menuId;


        if (isPlatform)
        {
            const string platform = "PLATFORM";
            var parent = await ResolvePlatParentAsync(platform, parentMenuId);
            if (parent is null)
            {
                return (false, "找不到可挂靠的父菜单：请选一个目录，或重启服务让「报表管理」目录补齐后再试。");
            }

            var existed = await Db.Queryable<PlatMenu>()
                .IgnoreAllFilters()
                .Where(x => x.Code == menuCode && x.TenantId == platform)
                .FirstAsync();
            if (existed is not null)
            {
                menuId = existed.Id;
                await Db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu
                    {
                        IsDeleted = false,
                        IsEnabled = true,
                        MstId = parent.Id,
                        Name = menuNameFinal,
                        Icon = menuIcon,
                        Path = path
                    })
                    .Where(x => x.Id == menuId)
                    .ExecuteCommandAsync();
            }
            else
            {
                menuId = YitIdHelper.NextId();
                await Db.Insertable(new PlatMenu
                {
                    Id = menuId,
                    MstId = parent.Id,
                    Code = menuCode,
                    Name = menuNameFinal,
                    Path = path,
                    Icon = menuIcon,
                    Type = SysMenuEnum.Tab,
                    PermissionCode = "sys_report:run",
                    Description = "报表发布页",
                    IsVisible = true,
                    IsEnabled = true,
                    IsLogOperation = false,
                    IsRefreshOnSwitch = true,
                    OrderNo = 200,
                    OpenMode = SysMenuOpenModeEnum.Tab,
                    TenantId = platform,
                    CreatedId = CreatedIdOfCurrentUser()
                }).ExecuteCommandAsync();
            }
        }
        else
        {
            var tenantId = (string.IsNullOrWhiteSpace(report.TenantId) ? HttpContextHelper.TenantId : report.TenantId)?.Trim();
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return (false, "无法确定报表所属租户。");
            }

            var parent = await ResolveTenantParentAsync(tenantId, parentMenuId);
            if (parent is null)
            {
                return (false, "找不到可挂靠的父菜单：请选一个目录，或重启服务让「报表管理」目录补齐后再试。");
            }

            var existed = await Db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.Code == menuCode && x.TenantId == tenantId)
                .FirstAsync();
            if (existed is not null)
            {
                menuId = existed.Id;
                await Db.Updateable<SysMenu>()
                    .SetColumns(x => new SysMenu
                    {
                        IsDeleted = false,
                        IsEnabled = true,
                        MstId = parent.Id,
                        Name = menuNameFinal,
                        Icon = menuIcon,
                        Path = path
                    })
                    .Where(x => x.Id == menuId)
                    .ExecuteCommandAsync();
            }
            else
            {
                menuId = YitIdHelper.NextId();
                await Db.Insertable(new SysMenu
                {
                    Id = menuId,
                    MstId = parent.Id,
                    Code = menuCode,
                    Name = menuNameFinal,
                    Path = path,
                    Icon = menuIcon,
                    Type = SysMenuEnum.Tab,
                    PermissionCode = "sys_report:run",
                    Description = "报表发布页",
                    IsVisible = true,
                    IsEnabled = true,
                    IsCustom = true,
                    IsLogOperation = false,
                    IsRefreshOnSwitch = true,
                    OrderNo = 200,
                    OpenMode = SysMenuOpenModeEnum.Tab,
                    TenantId = tenantId,
                    CreatedId = CreatedIdOfCurrentUser()
                }).ExecuteCommandAsync();
            }
        }

        await Db.Updateable<SysReport>()
            .SetColumns(x => new SysReport { MenuId = menuId })
            .Where(x => x.Id == report.Id)
            .ExecuteCommandAsync();

        return (true, "已发布到菜单；重新登录或刷新菜单后可见（发布页按报表编码取数）。");
    }

    /// <summary>
    /// 取消发布：软删菜单行并清空报表上的 MenuId。
    /// </summary>
    public async Task<(bool Ok, string Message)> UnpublishAsync(decimal reportId)
    {
        var report = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == reportId)
            .FirstAsync();
        if (report is null)
        {
            return (false, "报表不存在，或者不属于当前租户。");
        }

        if (report.MenuId is not > 0)
        {
            return (false, "该报表尚未发布到菜单。");
        }

        var menuId = report.MenuId!.Value;
        if (HttpContextHelper.IsPlatformUser)
        {
            await Db.Updateable<PlatMenu>()
                .SetColumns(x => new PlatMenu { IsDeleted = true, UpdatedId = CreatedIdOfCurrentUser(), UpdatedTime = DateTime.Now })
                .Where(x => x.Id == menuId)
                .ExecuteCommandAsync();
        }
        else
        {
            await Db.Updateable<SysMenu>()
                .SetColumns(x => new SysMenu { IsDeleted = true, UpdatedId = CreatedIdOfCurrentUser(), UpdatedTime = DateTime.Now })
                .Where(x => x.Id == menuId)
                .ExecuteCommandAsync();
        }

        // 不能用 UpdateColumns + WhereColumns（SqlSugar 在表达式模式下直接抛异常），
        // 与发布侧一样用 SetColumns 定值清空 MenuId。
        await Db.Updateable<SysReport>()
            .SetColumns(x => new SysReport { MenuId = null })
            .Where(x => x.Id == report.Id)
            .ExecuteCommandAsync();

        return (true, "已取消发布。");
    }

    /// <summary>
    /// 发布到菜单时可选的父菜单：目录（Type=Menu）优先，也允许挂到别的页签同级；
    /// 按钮不能当父节点（挂上去等于把报表塞进权限点里，导航不会显示）。
    /// </summary>
    public async Task<List<ReportMenuTargetDto>> MenuTargetsAsync()
    {
        var isPlatform = HttpContextHelper.IsPlatformUser;
        var rows = new List<ReportMenuTargetDto>();

        if (isPlatform)
        {
            const string platform = "PLATFORM";
            var menus = await Db.Queryable<PlatMenu>()
                .IgnoreAllFilters()
                .NotDel()
                .Where(x => x.TenantId == platform && x.Type != SysMenuEnum.Button)
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            foreach (var menu in menus)
            {
                rows.Add(new ReportMenuTargetDto
                {
                    Id = menu.Id,
                    MstId = menu.MstId,
                    Code = menu.Code,
                    Name = menu.Name,
                    Type = (int)menu.Type,
                    Path = menu.Path,
                    OrderNo = (int)menu.OrderNo,
                    Depth = menu.MstId > 0 ? 1 : 0,
                    ParentName = menus.FirstOrDefault(x => x.Id == menu.MstId)?.Name
                });
            }

            return rows
                .OrderBy(x => x.Depth)
                .ThenBy(x => x.OrderNo)
                .ThenBy(x => x.Name)
                .ToList();
        }

        var tenantId = HttpContextHelper.TenantId?.Trim();
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return rows;
        }

        var tenantMenus = await Db.Queryable<SysMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.TenantId == tenantId && x.Type != SysMenuEnum.Button)
            .OrderBy(x => x.OrderNo)
            .ToListAsync();

        foreach (var menu in tenantMenus)
        {
            rows.Add(new ReportMenuTargetDto
            {
                Id = menu.Id,
                MstId = menu.MstId,
                Code = menu.Code,
                Name = menu.Name,
                Type = (int)menu.Type,
                Path = menu.Path,
                OrderNo = (int)menu.OrderNo,
                Depth = menu.MstId > 0 ? 1 : 0,
                ParentName = tenantMenus.FirstOrDefault(x => x.Id == menu.MstId)?.Name
            });
        }

        return rows
            .OrderBy(x => x.Depth)
            .ThenBy(x => x.OrderNo)
            .ThenBy(x => x.Name)
            .ToList();
    }

    /// <summary>
    /// 找租户侧挂靠菜单：显式指定优先（必须同租户、非按钮），否则用「报表管理」目录，
    /// 再否则退回报表页签，最后取任意一级目录——旧库缺目录时也能发布。
    /// </summary>
    private async Task<SysMenu?> ResolveTenantParentAsync(string tenantId, decimal? parentMenuId)
    {
        if (parentMenuId is > 0)
        {
            return await Db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .NotDel()
                .Where(x => x.Id == parentMenuId.Value && x.TenantId == tenantId && x.Type != SysMenuEnum.Button)
                .FirstAsync();
        }

        var group = await Db.Queryable<SysMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.Code == "report_center" && x.TenantId == tenantId)
            .FirstAsync();
        if (group is not null)
        {
            return group;
        }

        var tab = await Db.Queryable<SysMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.Code == "sys_report" && x.TenantId == tenantId)
            .FirstAsync();
        if (tab is not null)
        {
            return tab;
        }

        return await Db.Queryable<SysMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.TenantId == tenantId && x.MstId == 0 && x.Type == SysMenuEnum.Menu)
            .OrderBy(x => x.OrderNo)
            .FirstAsync();
    }

    /// <summary>
    /// 找平台侧挂靠菜单：规则同 <see cref="ResolveTenantParentAsync"/>。
    /// </summary>
    private async Task<PlatMenu?> ResolvePlatParentAsync(string platform, decimal? parentMenuId)
    {
        if (parentMenuId is > 0)
        {
            return await Db.Queryable<PlatMenu>()
                .IgnoreAllFilters()
                .NotDel()
                .Where(x => x.Id == parentMenuId.Value && x.TenantId == platform && x.Type != SysMenuEnum.Button)
                .FirstAsync();
        }

        var group = await Db.Queryable<PlatMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.Code == "plat_report_center" && x.TenantId == platform)
            .FirstAsync();
        if (group is not null)
        {
            return group;
        }

        var tab = await Db.Queryable<PlatMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.Code == "plat_report" && x.TenantId == platform)
            .FirstAsync();

        return tab ?? await Db.Queryable<PlatMenu>()
            .IgnoreAllFilters()
            .NotDel()
            .Where(x => x.TenantId == platform && x.MstId == 0 && x.Type == SysMenuEnum.Menu)
            .OrderBy(x => x.OrderNo)
            .FirstAsync();
    }

    /// <summary>
    /// 按报表上的列定义（向导第二步保存的 ColumnDef）重排结果列、套标题/格式、去掉隐藏列。
    /// </summary>
    /// <remarks>
    /// 定义里没出现的字段追加在末尾：SQL 后来加了列不应该在页面上静默消失。
    /// 解析失败时按原样返回，列设置坏了不能把查询一起弄挂。
    /// </remarks>
    private static void ApplyColumnDefs(ReportRunResult result, SysReport report)
    {
        if (!result.Ok || string.IsNullOrWhiteSpace(report.ColumnDef) || result.Columns.Count == 0)
        {
            return;
        }

        List<ReportColumnDef>? defs;
        try
        {
            defs = JsonSerializer.Deserialize<List<ReportColumnDef>>(report.ColumnDef, JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (defs is null || defs.Count == 0)
        {
            return;
        }

        var ordered = defs
            .Where(x => !string.IsNullOrWhiteSpace(x.Field))
            .OrderBy(x => x.Sort)
            .ToList();

        var columns = new List<ReportColumnOutDto>();
        var indexes = new List<int>();
        foreach (var def in ordered)
        {
            var index = result.Columns.FindIndex(x => string.Equals(x.Field, def.Field, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                continue;
            }

            if (!def.Visible)
            {
                continue;
            }

            var column = result.Columns[index];
            if (!string.IsNullOrWhiteSpace(def.Label))
            {
                column.Label = def.Label!.Trim();
            }

            if (!string.IsNullOrWhiteSpace(def.Format))
            {
                column.Format = def.Format;
            }

            columns.Add(column);
            indexes.Add(index);
        }

        if (columns.Count == 0)
        {
            // 全被隐藏了：保留原始列，避免出现「有数据没列头」的空白表格
            return;
        }

        var declared = new HashSet<string>(ordered.Select(x => x.Field), StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < result.Columns.Count; i++)
        {
            if (declared.Contains(result.Columns[i].Field) || indexes.Contains(i))
            {
                continue;
            }

            columns.Add(result.Columns[i]);
            indexes.Add(i);
        }

        result.Columns = columns;
        result.Rows = result.Rows
            .Select(row => indexes.Select(i => i < row.Count ? row[i] : null).ToList())
            .ToList();
    }

    /// <summary>
    /// 按编码取报表（发布页只有编码，没有主键）。
    /// </summary>
    public async Task<SysReportOutDto?> GetByCodeAsync(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var id = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == code.Trim())
            .Select(x => x.Id)
            .FirstAsync();
        return id <= 0 ? null : await GetByIdAsync(id);
    }

    /// <summary>
    /// 按编码运行报表（发布页入口）。
    /// </summary>
    public async Task<ReportRunResult> RunByCodeAsync(string? code, ReportRunRequest request, bool allowCrossTenant)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Fail("缺少报表编码。");
        }

        var id = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == code.Trim())
            .Select(x => x.Id)
            .FirstAsync();
        if (id <= 0)
        {
            return Fail("报表不存在，或者不属于当前租户。");
        }

        request.Code = code.Trim();
        return await RunAsync(id, request, allowCrossTenant);
    }

    /// <summary>当前登录用户主键（菜单审计列用；取不到时退回 1 = 系统种子）</summary>
    private decimal CreatedIdOfCurrentUser()
    {
        var userId = UserContextService.UserId;
        return userId > 0 ? userId : 1;
    }

    /// <summary>
    /// 校验租户范围里的租户编码都存在
    /// </summary>
    private async Task<string?> ValidateTenantsAsync(List<string>? tenantIds)
    {
        var codes = (tenantIds ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
        {
            return "跨租户报表必须选择至少一个租户。";
        }

        var known = await Db.Queryable<SysTenant>()
            .NotDel()
            .Where(x => x.Code != null && codes.Contains(x.Code))
            .Select(x => x.Code!)
            .ToListAsync();

        var missing = codes.Where(x => !known.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
        return missing.Count == 0 ? null : $"租户不存在或已删除：{string.Join("、", missing)}。";
    }

    /// <summary>
    /// 回填数据集名称
    /// </summary>
    private async Task FillDatasetNamesAsync(List<SysReportOutDto>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        var ids = rows
            .Where(x => x.DatasetId > 0)
            .Select(x => x.DatasetId)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
        {
            return;
        }

        var datasets = await Db.Queryable<SysReportDataset>()
            .WithTenant()
            .NotDel()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new SysReportDataset { Id = x.Id, Name = x.Name })
            .ToListAsync();

        var names = datasets
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .ToDictionary(x => x.Id, x => x.Name!);

        foreach (var row in rows)
        {
            row.DatasetName = names.TryGetValue(row.DatasetId, out var name) ? name : string.Empty;
        }
    }

    /// <summary>
    /// 规范化：编码/名称、数据集、布局 JSON、纸张方向
    /// </summary>
    private async Task<string> NormalizeAsync(SysReportSaveDto data)
    {
        data.Code = data.Code?.Trim();
        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "报表编码不能为空！";
        }

        if (data.Code.Length > MaxCodeLength)
        {
            return $"报表编码不能超过 {MaxCodeLength} 个字符。";
        }

        data.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name.Trim();
        if (data.Name.Length > MaxCodeLength)
        {
            return $"报表名称不能超过 {MaxCodeLength} 个字符。";
        }

        if (data.DatasetId <= 0)
        {
            return "请选择数据集！";
        }

        var dataset = await Db.Queryable<SysReportDataset>()
            .WithTenant()
            .Where(x => x.Id == data.DatasetId)
            .FirstAsync();
        if (dataset is null)
        {
            return "选择的数据集不存在，或者不属于当前租户。";
        }

        if (!dataset.IsEnabled)
        {
            return $"数据集「{dataset.Name}」已停用，请先启用。";
        }

        // 只有 表格(0) / 看板画布(2) 两种布局（「图表(1)」「类 Excel(3)」均已取消）。
        // 写成白名单而不是区间判断——区间里留着 1/3，前端随便造一个就能存进一个永远没有设计入口的报表
        // （图表的历史问题就是这么来的：ChartDef 没有界面能写，Design.razor 一保存还会把类型改回画布）。
        if (data.LayoutMode is not ((int)ReportLayoutModeEnum.Table
            or (int)ReportLayoutModeEnum.Canvas))
        {
            return "布局方式不支持：只能选「表格」「看板」。";
        }

        foreach (var (name, json) in new[]
                 {
                     ("列定义", data.ColumnDef),
                     ("图表定义", data.ChartDef),
                     ("画布定义", data.CanvasDef),
                     ("参数定义", data.ParamDef)
                 })
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }

            if (!IsJson(json, out var jsonError))
            {
                return $"{name}不是合法 JSON：{jsonError}";
            }
        }

        if (!ReportScope.TryValidate(data.RowScopeDef, out var rowScopeError))
        {
            return $"行级权限规则不合法：{rowScopeError}";
        }

        if (!TryNormalizeBackground(data.BackgroundDef, out var backgroundError))
        {
            return backgroundError;
        }

        if (!ReportScope.TryValidate(data.ColumnScopeDef, out var columnScopeError))
        {
            return $"列级权限规则不合法：{columnScopeError}";
        }

        data.PageSize = Math.Clamp(data.PageSize <= 0 ? 50 : data.PageSize, 1, 5000);        data.PaperSize = string.IsNullOrWhiteSpace(data.PaperSize) ? "A4" : data.PaperSize.Trim().ToUpperInvariant();
        data.Orientation = string.IsNullOrWhiteSpace(data.Orientation) ? "Portrait" : data.Orientation.Trim();
        if (!string.Equals(data.Orientation, "Portrait", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(data.Orientation, "Landscape", StringComparison.OrdinalIgnoreCase))
        {
            data.Orientation = "Portrait";
        }

        data.Category = string.IsNullOrWhiteSpace(data.Category) ? "默认" : data.Category.Trim();
        if (data.Category.Length > 50)
        {
            return "报表类别不能超过 50 个字符。";
        }

        data.Remark = data.Remark?.Trim();
        if (data.CrossTenant)
        {
            if (!HttpContextHelper.IsPlatformUser)
            {
                return "只有平台管理员可以开启跨租户汇总。";
            }

            if (!dataset.CrossTenant)
            {
                return "该数据集没有开启跨租户，报表也不能开启。";
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 背景定义白名单校验：<c>{mode:"default|image|none", url, fileId, fit}</c>。
    /// <para>
    /// 不校验的话，前端随便塞一个 <c>background:url(javascript:…)</c> 之类的东西就会进到运行页和大屏的
    /// CSS 里（那些页面有匿名分享链接）；这里只允许站内路径或 http(s)、只允许三种填充方式。
    /// </para>
    /// </summary>
    private static bool TryNormalizeBackground(string? json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            error = $"背景定义不是合法 JSON：{ex.Message}";
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "背景定义必须是 JSON 对象。";
                return false;
            }

            var mode = root.TryGetProperty("mode", out var modeElement) && modeElement.ValueKind == JsonValueKind.String
                ? modeElement.GetString()?.Trim().ToLowerInvariant()
                : "default";
            if (mode is not ("default" or "image" or "none"))
            {
                error = "背景模式只能是 default / image / none。";
                return false;
            }

            if (root.TryGetProperty("fit", out var fitElement) && fitElement.ValueKind == JsonValueKind.String)
            {
                var fit = fitElement.GetString()?.Trim().ToLowerInvariant();
                if (fit is not ("cover" or "contain" or "repeat"))
                {
                    error = "背景填充方式只能是 cover / contain / repeat。";
                    return false;
                }
            }

            if (mode != "image")
            {
                return true;
            }

            var url = root.TryGetProperty("url", out var urlElement) && urlElement.ValueKind == JsonValueKind.String
                ? urlElement.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(url))
            {
                error = "选择图片背景时必须提供图片地址。";
                return false;
            }

            if (url.Length > 512)
            {
                error = "背景图片地址太长（不能超过 512 个字符）。";
                return false;
            }

            if (!url.StartsWith('/')
                && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                error = "背景图片地址必须是站内路径（/api/…）或 http(s) 地址。";
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// 是否是合法 JSON
    /// </summary>
    private static bool IsJson(string text, out string error)
    {
        error = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 把保存值写到实体上（用于软删行复活）
    /// </summary>
    private static void CopyTo(SysReport row, SysReportSaveDto data)
    {
        row.Name = data.Name!;
        row.Category = data.Category;
        row.DatasetId = data.DatasetId;
        row.LayoutMode = data.LayoutMode;
        row.ColumnDef = data.ColumnDef;
        row.ChartDef = data.ChartDef;
        row.CanvasDef = data.CanvasDef;
        row.BackgroundDef = data.BackgroundDef;
        row.ParamDef = data.ParamDef;
        row.RowScopeDef = data.RowScopeDef;
        row.ColumnScopeDef = data.ColumnScopeDef;
        row.PageSize = data.PageSize;
        row.PaperSize = data.PaperSize;
        row.Orientation = data.Orientation;
        row.PrintTemplateId = data.PrintTemplateId;
        row.CrossTenant = data.CrossTenant;
        row.Remark = data.Remark;
        row.IsEnabled = data.IsEnabled;
    }

    /// <summary>
    /// 失败结果
    /// </summary>
    private static ReportRunResult Fail(string message) => new() { Ok = false, Message = message };
}

/// <summary>
/// 报表服务接口
/// </summary>
public interface ISysReportService
    : IBaseServiceT<SysReport, SysReportSaveDto, SysReportOutDto, SysReportSearchDto>
{
    /// <summary>
    /// 运行报表
    /// </summary>
    /// <param name="reportId">报表主键</param>
    /// <param name="request">运行参数</param>
    /// <param name="allowCrossTenant">是否走跨租户入口</param>
    Task<ReportRunResult> RunAsync(decimal reportId, ReportRunRequest request, bool allowCrossTenant);

    /// <summary>
    /// 以分享链接的归属租户运行报表（匿名大屏入口；不套用行/列权限规则）
    /// </summary>
    /// <param name="reportId">报表主键</param>
    /// <param name="tenantId">分享记录的归属租户</param>
    /// <param name="request">运行参数</param>
    Task<ReportRunResult> RunSharedAsync(decimal reportId, string? tenantId, ReportRunRequest request);

    /// <summary>
    /// 发布到菜单
    /// </summary>
    /// <param name="reportId">报表主键</param>
    /// <param name="parentMenuId">挂靠的父菜单 Id（空 = 「报表管理」目录）</param>
    /// <param name="menuName">菜单显示名（空 = 报表名）</param>
    /// <param name="icon">菜单图标（空 = 默认）</param>
    Task<(bool Ok, string Message)> PublishAsync(
        decimal reportId,
        decimal? parentMenuId = null,
        string? menuName = null,
        string? icon = null);

    /// <summary>
    /// 发布到菜单时可选的父菜单（目录优先；不含按钮）
    /// </summary>
    Task<List<ReportMenuTargetDto>> MenuTargetsAsync();

    /// <summary>
    /// 取消发布
    /// </summary>
    Task<(bool Ok, string Message)> UnpublishAsync(decimal reportId);

    /// <summary>
    /// 按编码取报表
    /// </summary>
    Task<SysReportOutDto?> GetByCodeAsync(string? code);

    /// <summary>
    /// 按编码运行报表
    /// </summary>
    Task<ReportRunResult> RunByCodeAsync(string? code, ReportRunRequest request, bool allowCrossTenant);
}
