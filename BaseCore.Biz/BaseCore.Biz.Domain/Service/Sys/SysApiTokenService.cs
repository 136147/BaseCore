using BaseCore.Core.Middle;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using LogHelper;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using SqlSugar;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 外部接口访问授权（API Token / API Key）服务
    /// </summary>
    /// <remarks>
    /// 参照 AI 服务的 API Key 模式：
    /// <list type="number">
    /// <item>申请：生成明文令牌，只在申请/重新生成的响应里返回一次，库里只存 SHA-256 与前缀；</item>
    /// <item>使用：外部系统带 <c>X-Api-Token</c> 头调用本系统接口，鉴权链（JwtHandler）先校验令牌；</item>
    /// <item>授权：按「控制器:动作」白名单（Scopes）判定，留空即一律拒绝；</item>
    /// <item>生命周期：可设到期时间、可停用、可删除、可重新生成（旧的立即失效）。</item>
    /// </list>
    /// 令牌明文格式：<c>bcak_</c> + 43 位 base64url（32 字节随机数）。
    /// </remarks>
    public class SysApiTokenService
        : BaseServiceT<SysApiToken, SysApiTokenSaveDto, SysApiTokenOutDto, SysApiTokenSearchDto>, ISysApiTokenService
    {
        /// <summary>令牌明文前缀</summary>
        public const string TokenScheme = ApiTokenContract.Scheme;

        /// <summary>可访问范围的精确语法：*、控制器、控制器:*、控制器:动作、/路径前缀</summary>
        private static readonly Regex ScopeRegex = new(@"^(\*|/[^\s]*|[A-Za-z0-9_\-]+(:([A-Za-z0-9_\-\*]+))?)$", RegexOptions.Compiled);

        /// <summary>编码语法（与「应用配置」一致，小写字母/数字/下划线/中划线）</summary>
        private static readonly Regex CodeRegex = new(@"^[a-z0-9][a-z0-9_\-]*$", RegexOptions.Compiled);

        /// <summary>
        /// 当前请求是不是在为「平台」维护接口令牌
        /// </summary>
        /// <remarks>
        /// 平台页面登录身份的 <c>TenantId</c> 就是 <see cref="BrandingScope.PlatformTenantCode"/>（PLATFORM），
        /// 租户页面则是租户编码，所以用它就能区分两套令牌：
        /// <list type="bullet">
        /// <item><b>平台令牌</b>：只能授权 <c>Plat*</c> 控制器（平台接口），<c>*</c> 表示「全部平台接口」；</item>
        /// <item><b>租户令牌</b>：不能授权 <c>Plat*</c> 控制器（平台接口本来也被 <c>Security:UsePlatApiIsolation</c> 挡住）。</item>
        /// </list>
        /// 保存时按这个模式校验范围，调用时再由 <c>JwtHandler</c> 拦一次，界面与网关两边都不会串。
        /// </remarks>
        private static bool IsPlatformScopeMode =>
            string.Equals(HttpContextHelper.TenantId, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase);

        /// <summary>平台控制器的名字前缀（PlatTenant / PlatRole / PlatApiToken …）</summary>
        public const string PlatformControllerPrefix = "Plat";

        /// <summary>
        /// 「定时任务令牌」的授权标记。
        /// </summary>
        /// <remarks>
        /// 调度服务（BaseCore.JobHost）按任务的 URL 调本系统的业务接口，接口清单没法预先枚举
        /// （任务随时新增），所以用这个固定标记表示「调度身份可访问全部业务接口」。
        /// 勾选它的令牌只由调度服务持有；租户隔离仍按令牌自身的 TenantId 生效，不会跨租户。
        /// </remarks>
        public const string JobScope = "job:*";

        /// <summary>
        /// 当前请求作用域租户：平台页 = PLATFORM，租户页 = 本租户；基础数据页带 X-Act-Tenant 时以数据租户为准
        /// </summary>
        private static string? CurrentScopeTenantId =>
            string.IsNullOrWhiteSpace(HttpContextHelper.DataTenantId)
                ? HttpContextHelper.TenantId
                : HttpContextHelper.DataTenantId;

        /// <summary>
        /// 租户作用域是不是「平台」：<c>PLATFORM</c>，以及平台令牌落库时常见的空租户。
        /// </summary>
        /// <remarks>
        /// 平台账号自己的 <c>TENANTID</c> 在库里可能是空串（历史数据），只认 <c>PLATFORM</c> 会把平台令牌误判成租户令牌，
        /// 导致「平台令牌只能绑平台用户」的校验拿租户口径去查平台账号而报「不属于当前租户」。
        /// </remarks>
        private static bool IsPlatformScope(string? tenantId)
            => string.IsNullOrWhiteSpace(tenantId)
               || string.Equals(tenantId, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase);


        /// <summary>
        /// 把「运行账号的登录账号」解析成 SYS_USER.ID。
        /// </summary>
        /// <param name="runUserCode">界面上填的用户名；<c>null</c>=不修改（编辑时保持原值），空串=解绑（回到沿用签发人）</param>
        /// <param name="scopeTenantId">令牌作用域租户：PLATFORM 只允许绑平台用户（平台管理员/超管），其它租户只允许绑本租户用户</param>
        /// <remarks>
        /// 运行账号是「令牌代表谁写数据」，所以必须真实存在且不能跨作用域：
        /// 平台令牌绑到租户用户（或反之）会让 <c>TenantId</c> 与业务身份错位，数据范围/审计都会串。
        /// </remarks>
        private async Task<decimal?> ResolveRunUserIdAsync(string? runUserCode, string? scopeTenantId)
        {
            if (runUserCode is null)
            {
                return null;
            }

            var code = runUserCode.Trim();
            if (code.Length == 0)
            {
                return null;
            }

            var isPlatform = IsPlatformScope(scopeTenantId);
            var query = DbNow.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => x.UserName == code && !x.IsDeleted);

            query = isPlatform
                ? query.Where(x => x.UserType == SysUserTypeEnum.PlatformAdmin || x.UserType == SysUserTypeEnum.SuperAdmin)
                : query.Where(x => x.TenantId == scopeTenantId
                    && (x.UserType == SysUserTypeEnum.TenantUser || x.UserType == SysUserTypeEnum.Service));

            var user = await query.FirstAsync();
            if (user is null)
            {
                throw Oops.Oh(isPlatform
                    ? $"运行账号 {code} 不存在，或不是平台用户。"
                    : $"运行账号 {code} 不存在，或不属于当前租户。");
            }

            return user.Id;
        }

        #region 申请 / 重新生成

        /// <summary>
        /// 申请令牌：返回明文（仅此一次）
        /// </summary>
        public async Task<SysApiTokenCreateResult> CreateAsync(SysApiTokenCreateRequest request)
        {
            var save = new SysApiTokenSaveDto
            {
                Code = request.Code,
                Name = request.Name,
                Scopes = request.Scopes,
                ExpireTime = request.ExpireTime,
                AllowIps = request.AllowIps,
                Description = request.Description,
                RunUserCode = request.RunUserCode,
                IsEnabled = true
            };

            var token = NewSecret(out var prefix, out var hash);
            save.SecretPrefix = prefix;
            save.SecretHash = hash;

            var id = await AddRtIdAsync(save);

            return new SysApiTokenCreateResult
            {
                Id = id,
                Code = save.Code,
                Name = save.Name,
                Token = token,
                Scopes = save.Scopes,
                ExpireTime = save.ExpireTime
            };
        }

        /// <summary>
        /// 重新生成令牌：旧的明文立即失效（哈希被替换），其它配置保留
        /// </summary>
        public async Task<SysApiTokenCreateResult> RegenerateAsync(decimal id)
        {
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == id && !x.IsDeleted)
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            await EnsureInDataScopeAsync(id);

            var token = NewSecret(out var prefix, out var hash);
            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.SecretPrefix == prefix)
                .SetColumns(x => x.SecretHash == hash)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return new SysApiTokenCreateResult
            {
                Id = row.Id,
                Code = row.Code,
                Name = row.Name,
                Token = token,
                Scopes = row.Scopes,
                ExpireTime = row.ExpireTime
            };
        }

        /// <summary>
        /// 启用 / 停用：给运维做应急处置（停用后令牌立刻不可用，配置、授权范围、历史日志都保留）
        /// </summary>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == id && !x.IsDeleted)
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            await EnsureInDataScopeAsync(id);

            // 停用是「把值改成 false」，基类的通用更新会因为 ignoreAllDefaultValue 把 false 当没填，
            // 所以这里单独写列，和 UpdAsync 里的处理一致。
            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.IsEnabled == enabled)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return true;
        }

        #endregion

        #region 新增 / 修改

        /// <summary>
        /// 新增（通用入口也自动生成密钥，只是明文不回传——界面用 CreateAsync 走「申请」）
        /// </summary>
        public override async Task<bool> AddAsync(SysApiTokenSaveDto data)
        {
            // 通用「新增」入口也生成密钥，只是明文不回传（界面的「申请」走 CreateAsync 拿明文）
            NewSecret(out var prefix, out var hash);
            data.SecretPrefix = prefix;
            data.SecretHash = hash;

            return await base.AddAsync(data);
        }

        /// <summary>
        /// 新增前检查：编码/名称/范围/有效期
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysApiTokenSaveDto data)
        {
            NormalizeBasic(data);
            data.Scopes = await CompactScopesAsync(data.Scopes);

            var (valid, message) = ValidateFields(data.Code, data.Name, data.Scopes, data.ExpireTime, data.AllowIps, IsPlatformScopeMode);
            if (!valid)
            {
                return (false, message);
            }

            // 运行账号：把界面填的账号解析成 SYS_USER.ID（新增时没填=不绑定，沿用签发人）
            data.UserId = await ResolveRunUserIdAsync(data.RunUserCode, CurrentScopeTenantId);

            var exists = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .AnyAsync(x => x.Code == data.Code && x.TenantId == data.TenantId && !x.IsDeleted && x.IsEnabled);

            if (exists)
            {
                return (false, $"应用编码 {data.Code} 已存在，请换一个。");
            }

            return (true, "检查通过");
        }

        /// <summary>
        /// 修改前检查（部分更新时承旧值）
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysApiTokenSaveDto data)
        {
            var old = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == data.Id && !x.IsDeleted)
                .FirstAsync();

            if (old == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            data.Code = string.IsNullOrWhiteSpace(data.Code) ? old.Code : data.Code.Trim().ToLowerInvariant();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? old.Name : data.Name.Trim();
            data.Scopes = data.Scopes is null ? old.Scopes : data.Scopes;
            data.AllowIps = data.AllowIps is null ? old.AllowIps : data.AllowIps;
            data.Description = data.Description ?? old.Description;
            // 省略/传 null = 清空到期时间（改回永久有效）；传值则统一成本地时间再校验
            data.ExpireTime = NormalizeExpireTime(data.ExpireTime);
            data.Scopes = await CompactScopesAsync(data.Scopes);

            // 运行账号：不传（null）=保持原值；传空串=解绑，回到「沿用签发人」
            data.UserId = data.RunUserCode is null
                ? old.UserId
                : await ResolveRunUserIdAsync(data.RunUserCode, old.TenantId);

            var (valid, message) = ValidateFields(data.Code, data.Name, data.Scopes, data.ExpireTime, data.AllowIps, IsPlatformScopeMode);
            if (!valid)
            {
                return (false, message);
            }

            var duplicated = await DbNow.Queryable<SysApiToken>().ForPlatform().AnyAsync(x =>
                x.Code == data.Code && x.Id != data.Id && x.TenantId == old.TenantId && !x.IsDeleted && x.IsEnabled);
            if (duplicated)
            {
                return (false, $"应用编码 {data.Code} 已存在，请换一个。");
            }

            return (true, "检查通过");
        }

        /// <summary>
        /// 修改：显式写入「可空/可置零」的列
        /// </summary>
        /// <remarks>
        /// 基类用 <c>IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)</c>，
        /// <c>false</c>/<c>0</c>/空串会被当成“没填”，所以「停用」「清空到期时间」这类更新必须自己写列。
        /// </remarks>
        public override async Task<bool> UpdAsync(SysApiTokenSaveDto data)
        {
            var updated = await base.UpdAsync(data);
            if (!updated)
            {
                return false;
            }

            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.IsEnabled == data.IsEnabled)
                .SetColumns(x => x.Scopes == data.Scopes)
                .SetColumns(x => x.ExpireTime == data.ExpireTime)
                .SetColumns(x => x.AllowIps == data.AllowIps)
                // 运行账号也要显式写：解绑时是 null，基类的「忽略 null 列」会把它跳过
                .SetColumns(x => x.UserId == data.UserId)
                .Where(x => x.Id == data.Id)
                .ExecuteCommandAsync();

            return true;
        }

        #endregion

        #region 查询

        /// <summary>
        /// 分页：回填状态文案
        /// </summary>
        public override async Task<PagedRes<SysApiTokenOutDto>> GetPageListAsync(SysApiTokenSearchDto data, bool withTenant = true)
        {
            var page = await base.GetPageListAsync(data, withTenant);
            var now = DateTime.Now;
            foreach (var row in page.Datas)
            {
                row.TokenStatus = !row.IsEnabled
                    ? "已停用"
                    : row.ExpireTime.HasValue && row.ExpireTime.Value <= now ? "已过期" : "正常";
            }

            await FillRunUserAsync(page.Datas);
            return page;
        }

        /// <summary>
        /// 详情：同样回填运行账号（按 Id 取详情时编辑弹窗也要能显示当前绑定的账号）
        /// </summary>
        public override async Task<SysApiTokenOutDto> GetByIdAsync(decimal id)
        {
            var row = await base.GetByIdAsync(id);
            if (row is not null)
            {
                await FillRunUserAsync(new[] { row });
            }

            return row;
        }

        /// <summary>
        /// 运行账号回填：把 SYS_USER.ID 翻成「登录账号 / 昵称」，列表与编辑弹窗都靠它显示
        /// </summary>
        private async Task FillRunUserAsync(IReadOnlyCollection<SysApiTokenOutDto>? rows)
        {
            if (rows is null || rows.Count == 0)
            {
                return;
            }

            var ids = rows.Where(x => x.UserId is > 0).Select(x => x.UserId!.Value).Distinct().ToList();
            if (ids.Count == 0)
            {
                return;
            }

            var users = await DbNow.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Id, x.UserName, x.NickName })
                .ToListAsync();

            var map = users.ToDictionary(x => x.Id);
            foreach (var row in rows)
            {
                if (row.UserId is not > 0 || !map.TryGetValue(row.UserId!.Value, out var user))
                {
                    continue;
                }

                row.RunUserCode = user.UserName;
                row.RunUserName = string.IsNullOrWhiteSpace(user.NickName) ? user.UserName : user.NickName;
            }
        }

        /// <summary>
        /// 可绑定的运行账号清单（令牌界面「运行账号」下拉用）
        /// </summary>
        /// <remarks>
        /// 选择范围与「运行账号」保存时的校验口径一致：平台令牌只列平台用户（平台管理员 / 超级管理员），
        /// 租户令牌只列本租户用户（租户用户 / 服务账号）。这样下拉里出现的一定存得进去，
        /// 也不会把别的租户的账号暴露出来。
        /// </remarks>
        public async Task<List<SysApiTokenUserOptionDto>> GetRunUserOptionsAsync()
        {
            var scopeTenantId = CurrentScopeTenantId;
            var isPlatform = IsPlatformScope(scopeTenantId);

            var query = DbNow.Queryable<SysUser>().ForPlatform().Where(x => !x.IsDeleted);

            query = isPlatform
                ? query.Where(x => x.UserType == SysUserTypeEnum.PlatformAdmin || x.UserType == SysUserTypeEnum.SuperAdmin)
                : query.Where(x => x.TenantId == scopeTenantId
                                   && (x.UserType == SysUserTypeEnum.TenantUser || x.UserType == SysUserTypeEnum.Service));

            // 先投影成匿名类型再落 DTO：UserName/NickName 在实体里是可空的，
            // 直接投影到非空属性会带出 CS8601 警告，这里统一在内存里补默认值
            var users = await query.OrderBy(x => x.UserName)
                .Select(x => new
                {
                    x.Id,
                    Code = x.UserName,
                    Name = x.NickName,
                    UserType = (int)x.UserType
                })
                .ToListAsync();

            var options = new List<SysApiTokenUserOptionDto>(users.Count);
            foreach (var user in users)
            {
                var code = user.Code ?? string.Empty;
                options.Add(new SysApiTokenUserOptionDto
                {
                    Id = user.Id,
                    Code = code,
                    Name = string.IsNullOrWhiteSpace(user.Name) ? code : user.Name,
                    UserType = user.UserType
                });
            }

            return options;
        }

        /// <summary>
        /// 单独绑定 / 解绑运行账号（操作列的「运行账号」按钮）
        /// </summary>
        /// <remarks>
        /// 只改运行账号这一列，不碰令牌的范围/有效期等其它配置：把改身份做成独立动作，
        /// 就不会因为保存一次表单顺手把别人调好的范围覆盖掉。<c>runUserCode</c> 空 = 解绑（回到沿用签发人）。
        /// </remarks>
        public async Task<bool> SetRunUserAsync(decimal id, string? runUserCode)
        {
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == id && !x.IsDeleted)
                .Select(x => new { x.Id, x.TenantId })
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            await EnsureInDataScopeAsync(id);

            var userId = await ResolveRunUserIdAsync(runUserCode, row.TenantId);

            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.UserId == userId)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return true;
        }

        /// <summary>
        /// 可授权的接口清单（树形：菜单页签 → 按钮；排除令牌管理自身与登录类接口）
        /// </summary>
        /// <remarks>
        /// <para>
        /// 界面按「页签 → 按钮」<b>两级</b>展示：勾页签 = 勾它下面所有按钮，勾按钮 = 授权这个按钮对应的接口。
        /// 控制器是代码里的实现细节，菜单上并没有这一层，所以不再输出控制器层（多一层只会让人误读菜单结构）。
        /// </para>
        /// <para>
        /// 每行都带上<b>页签名称 / 按钮名称 / 权限码 / 接口值</b>，管理员不用再靠猜「ApiAccessLog:List 是哪个功能」。
        /// 同一个按钮（权限码）可能覆盖多个动作（如 <c>PlatJob:List</c> 与 <c>PlatJob:Tenants</c> 都是 <c>plat_job:list</c>），
        /// 这时合并成一行，<see cref="SysApiScopeActionDto.Values"/> 里放全部授权值，勾一次就把它们一起授出去。
        /// </para>
        /// <para>
        /// 权限码取的是鉴权链路的同一份解析结果（<see cref="JwtHandler.ResolvePermissionCodesFor"/>），
        /// 所以清单里显示什么码，运行时就是按什么码拦；没挂菜单按钮的动作（如批量删除 <c>Dels</c>）
        /// 会标成「未挂菜单按钮」，仍然可以授权，只是页面没有入口。
        /// </para>
        /// </remarks>
        public async Task<List<SysApiScopeGroupDto>> GetAvailableApisAsync()
        {
            var items = await CollectApiItemsAsync();
            var index = await LoadScopeMenuIndexAsync();

            var groups = new List<SysApiScopeGroupDto>();
            var groupMap = new Dictionary<string, SysApiScopeGroupDto>(StringComparer.OrdinalIgnoreCase);
            var rowMap = new Dictionary<string, SysApiScopeActionDto>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                var parts = item.Value.Split(':', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                var controllerName = parts[0];
                var actionName = parts[1];

                // 一个动作可能登记了多个权限码（备选码）：优先挑「真的挂了菜单按钮」的那个，
                // 界面上的按钮名与权限码才是同一行；都没挂按钮才退回第一个码。
                var codes = JwtHandler.ResolvePermissionCodesFor(controllerName, actionName);
                ScopeMenuRow? button = null;
                ScopeMenuRow? tab = null;
                foreach (var code in codes)
                {
                    if (!index.Buttons.TryGetValue(code, out var candidate)
                        || !index.Tabs.TryGetValue(candidate.MstId, out var ownerTab))
                    {
                        // 按钮找不到、或它的父行不是页签（挂错/父行被删）：当成没有菜单按钮
                        continue;
                    }

                    button = candidate;
                    tab = ownerTab;
                    break;
                }

                var permissionCode = button?.PermissionCode ?? codes.FirstOrDefault();

                var groupKey = tab?.Code is { Length: > 0 } tabCode ? tabCode : $"ctrl:{controllerName}";
                if (!groupMap.TryGetValue(groupKey, out var group))
                {
                    group = new SysApiScopeGroupDto
                    {
                        Key = groupKey,
                        Name = tab?.Name is { Length: > 0 } tabName ? tabName : item.Group,
                        FromMenu = tab is not null
                    };
                    groupMap[groupKey] = group;
                    groups.Add(group);
                }

                // 有按钮：一个按钮一行（同一权限码的多个动作合并）；没按钮：接口自己一行
                var rowKey = button is not null
                    ? $"{groupKey}|{button.PermissionCode}"
                    : $"{groupKey}|{item.Value}";
                if (rowMap.TryGetValue(rowKey, out var row))
                {
                    if (!row.Values.Contains(item.Value, StringComparer.OrdinalIgnoreCase))
                    {
                        row.Values.Add(item.Value);
                    }

                    continue;
                }

                row = new SysApiScopeActionDto
                {
                    Value = item.Value,
                    Action = actionName,
                    Name = button?.Name is { Length: > 0 } buttonName ? buttonName : actionName,
                    PermissionCode = permissionCode,
                    HasMenuButton = button is not null
                };
                row.Values.Add(item.Value);
                rowMap[rowKey] = row;
                group.Actions.Add(row);
            }

            // 定时任务：调度侧要按任务配置调任意业务接口，单独给一个范围
            groups.Add(new SysApiScopeGroupDto
            {
                Key = "special:job",
                Name = "定时任务",
                Actions =
                {
                    new SysApiScopeActionDto
                    {
                        Value = JobScope,
                        Action = "*",
                        Name = "全部业务接口",
                        PermissionCode = JobScope,
                        HasMenuButton = false,
                        IsSpecialScope = true,
                        Values = { JobScope }
                    }
                }
            });

            // 有菜单页签的按菜单顺序排，没有页签的（ctrl: 前缀）排后面、按名称排
            return groups
                .OrderBy(x => x.FromMenu ? 0 : 1)
                .ThenBy(x => x.FromMenu ? index.TabOrderOf(x.Key) : decimal.MaxValue)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>扁平的可授权接口清单（合并范围、校验范围时用）</summary>
        private Task<List<SysApiScopeItem>> CollectApiItemsAsync()
        {
            // 排除：令牌管理自身、登录类接口、后台界面专用接口（Ui*）、框架泛型基类
            var skipControllers = new[] { "SysApiToken", "PlatApiToken", "Auth", "PlatAuth", "Captcha", "ExtAppTicket" };
            var skipPrefixes = new[] { "Ui", "BaseModel", "BaseMst" };
            // 平台模式（平台管理员在维护平台令牌）只列平台接口；租户模式排除平台接口
            var platformOnly = IsPlatformScopeMode;

            var list = new List<SysApiScopeItem>();
            try
            {
                var provider = ServiceResolver.Get<IActionDescriptorCollectionProvider>();
                if (provider is null)
                {
                    // 设计时/自检环境没有 ActionDescriptor 集合：返回空清单，而不是抛异常。
                    return Task.FromResult(list);
                }

                foreach (var descriptor in provider.ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
                {
                    if (skipControllers.Any(x => string.Equals(x, descriptor.ControllerName, StringComparison.OrdinalIgnoreCase))
                        || skipPrefixes.Any(x => descriptor.ControllerName.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    // 平台令牌只看得到平台接口，租户令牌只看得到租户接口
                    var isPlatformApi = descriptor.ControllerName.StartsWith(PlatformControllerPrefix, StringComparison.OrdinalIgnoreCase);
                    if (isPlatformApi != platformOnly)
                    {
                        continue;
                    }

                    var group = descriptor.ControllerTypeInfo.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                        .OfType<System.ComponentModel.DescriptionAttribute>()
                        .FirstOrDefault()?.Description ?? descriptor.ControllerName;

                    list.Add(new SysApiScopeItem
                    {
                        Value = $"{descriptor.ControllerName}:{descriptor.ActionName}",
                        Text = $"{group} · {descriptor.ActionName}",
                        Group = group
                    });
                }
            }
            catch
            {
                // 接口清单只是界面辅助，取不到就返回空列表，不影响令牌功能
            }

            return Task.FromResult(list
                .GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.First())
                .OrderBy(x => x.Group, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Text, StringComparer.OrdinalIgnoreCase)
                .ToList());
        }

        /// <summary>菜单索引：权限码 → 按钮行，页签 ID → 页签行（平台令牌读 <c>PLAT_MENU</c>，租户读 <c>SYS_MENU</c>）</summary>
        private sealed class ScopeMenuIndex
        {
            public Dictionary<string, ScopeMenuRow> Buttons { get; } = new(StringComparer.OrdinalIgnoreCase);

            public Dictionary<decimal, ScopeMenuRow> Tabs { get; } = new();

            public decimal TabOrderOf(string tabCode)
                => Tabs.Values.Where(x => string.Equals(x.Code, tabCode, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.OrderNo)
                    .FirstOrDefault();
        }

        private sealed class ScopeMenuRow
        {
            public decimal Id { get; set; }

            public decimal MstId { get; set; }

            public string? Code { get; set; }

            public string? Name { get; set; }

            public string? PermissionCode { get; set; }

            public decimal OrderNo { get; set; }
        }

        /// <summary>
        /// 读当前作用域的菜单行，建「权限码 → 按钮」「页签 → 名称」索引；取不到就返回空索引（界面回落控制器/动作名）。
        /// </summary>
        private async Task<ScopeMenuIndex> LoadScopeMenuIndexAsync()
        {
            var index = new ScopeMenuIndex();
            try
            {
                List<ScopeMenuRow> rows;
                if (IsPlatformScopeMode)
                {
                    // 平台菜单就是 PLATFORM 这一份，不要再按「当前数据租户」过滤：
                    // 平台在基础数据页可能带着 X-Act-Tenant（模板租户），按它过滤会把平台菜单全过滤掉，
                    // 界面就只剩控制器名、看不到页签与按钮名称。
                    rows = await DbNow.Queryable<PlatMenu>()
                        .NotDel()
                        .Where(x => x.Type == SysMenuEnum.Button || x.Type == SysMenuEnum.Tab || x.Type == SysMenuEnum.Menu)
                        .Select(x => new ScopeMenuRow
                        {
                            Id = x.Id,
                            MstId = x.MstId,
                            Code = x.Code,
                            Name = x.Name,
                            PermissionCode = x.PermissionCode,
                            OrderNo = x.OrderNo
                        })
                        .ToListAsync();
                }
                else
                {
                    rows = await DbNow.Queryable<SysMenu>()
                        .WithTenantOrGlobal()
                        .NotDel()
                        .Where(x => x.Type == SysMenuEnum.Button || x.Type == SysMenuEnum.Tab || x.Type == SysMenuEnum.Menu)
                        .Select(x => new ScopeMenuRow
                        {
                            Id = x.Id,
                            MstId = x.MstId,
                            Code = x.Code,
                            Name = x.Name,
                            PermissionCode = x.PermissionCode,
                            OrderNo = x.OrderNo
                        })
                        .ToListAsync();
                }

                foreach (var row in rows.Where(x => !string.IsNullOrWhiteSpace(x.PermissionCode)))
                {
                    index.Buttons[row.PermissionCode!] = row;
                }

                foreach (var row in rows.Where(x => string.IsNullOrWhiteSpace(x.PermissionCode)))
                {
                    index.Tabs[row.Id] = row;
                }
            }
            catch (Exception ex)
            {
                // 菜单只是显示辅助：取不到就按控制器名/动作名显示，不影响授权
                LogSaveHelper.LogSaveError(ex, "[降级] 读取接口授权范围菜单索引失败");
            }

            return index;
        }

        #endregion

        #region 鉴权（供 JwtHandler 调用）

        /// <summary>
        /// 校验令牌：命中则返回调用身份，未命中返回 null
        /// </summary>
        public async Task<SysApiTokenAuthInfo?> ValidateTokenAsync(string rawToken)
        {
            if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length is < 10 or > 200)
            {
                return null;
            }

            var hash = Sha256Hex(rawToken.Trim());
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.SecretHash == hash && !x.IsDeleted)
                .FirstAsync();

            if (row == null || !row.IsEnabled)
            {
                return null;
            }

            if (row.ExpireTime.HasValue && row.ExpireTime.Value <= DateTime.Now)
            {
                return null;
            }

            return new SysApiTokenAuthInfo
            {
                TokenId = row.Id,
                Code = row.Code,
                Name = row.Name,
                Scopes = row.Scopes,
                AllowIps = row.AllowIps,
                TenantId = row.TenantId,
                // 运行账号优先；没绑定（历史数据/没选）才回落到签发人——保持旧行为可解释：
                // 「我没指定运行账号」时，令牌继续以签发人的身份调用。
                UserId = row.UserId is > 0 ? row.UserId.Value : row.CreatedId ?? 0,
                CreatedId = row.CreatedId ?? 0
            };
        }

        /// <summary>
        /// 记录一次成功调用（次数 + 最后使用时间），失败不影响请求
        /// </summary>
        public async Task RecordUsageAsync(decimal tokenId)
        {
            try
            {
                var now = DateTime.Now;
                await DbNow.Updateable<SysApiToken>()
                    .SetColumns(x => x.LastUsedTime == now)
                    .SetColumns(x => x.UseCount == x.UseCount + 1)
                    .Where(x => x.Id == tokenId)
                    .ExecuteCommandAsync();
            }
            catch
            {
                // 统计信息写失败不影响业务调用
            }
        }

        /// <summary>
        /// 判断某个接口是否在令牌的授权范围内
        /// </summary>
        public static bool IsPathAllowed(string? scopes, string controller, string action, string path)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return false;
            }

            var full = $"{controller}:{action}";
            foreach (var raw in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var pattern = raw.Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }

                if (pattern == "*")
                {
                    return true;
                }

                // 定时任务令牌：调度侧要按任务配置调任意业务接口，这里统一放行。
                // 跨租户防护不依赖范围白名单，而是令牌自身的 TenantId（JwtHandler 写入 claim，全局租户过滤器生效）。
                if (string.Equals(pattern, JobScope, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // 路径前缀（如 /api/File/）
                if (pattern.StartsWith('/'))
                {
                    var prefix = pattern.TrimEnd('*');
                    if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                var parts = pattern.Split(':');
                if (parts.Length == 1)
                {
                    if (string.Equals(parts[0], controller, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                if (!string.Equals(parts[0], controller, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (parts[1] == "*" || string.Equals(parts[1], action, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            _ = full;
            return false;        }

        /// <summary>
        /// 是否是「定时任务令牌」（Scopes 里含 <see cref="JobScope"/>）
        /// </summary>
        /// <remarks>
        /// 定时任务是服务端到服务端调用，目标接口由任务配置决定，所以它要越过「平台接口隔离」这类按控制器前缀的静态规则；
        /// 仍然保留 IP 白名单、到期时间、启用状态与租户隔离，不会因此变成无限制令牌。
        /// </remarks>
        public static bool HasJobScope(string? scopes)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return false;
            }

            foreach (var raw in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(raw.Trim(), JobScope, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 判断来源 IP 是否允许（留空=不限制；支持 10.0.0.* 这样的通配）
        /// </summary>
        public static bool IsIpAllowed(string? allowIps, string? ip)
        {
            if (string.IsNullOrWhiteSpace(allowIps))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(ip))
            {
                return false;
            }

            foreach (var raw in allowIps.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var pattern = raw.Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }

                if (pattern.EndsWith('*'))
                {
                    if (ip.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                if (string.Equals(pattern, ip, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion

        #region 内部方法

        /// <summary>规范化编码 / 名称 / 到期时间（校验放到压缩范围之后做）</summary>
        private static void NormalizeBasic(SysApiTokenSaveDto data)
        {
            data.Code = string.IsNullOrWhiteSpace(data.Code) ? null : data.Code.Trim().ToLowerInvariant();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name.Trim();
            data.ExpireTime = NormalizeExpireTime(data.ExpireTime);
        }

        /// <summary>
        /// 压缩授权范围：整模块全选时合并成「控制器:*」
        /// </summary>
        /// <remarks>
        /// <c>Scopes</c> 列是 2000 字符（CodeFirst 只补列不改列，改不长），而可选接口有 200 多个，
        /// 界面上「全选 + 全部移入」之后逐条写「控制器:动作」必然超过 2000 字符，保存就会报「接口范围过长」。
        /// 整模块全选和「控制器:*」本来等价，所以入库前先合并：
        /// <list type="bullet">
        /// <item>出现 <c>*</c> → 只留 <c>*</c>；</item>
        /// <item>某控制器的动作全部被选中 → 换成 <c>控制器:*</c>；</item>
        /// <item><c>控制器:*</c> 与 <c>/路径</c> 这类范围原样保留。</item>
        /// </list>
        /// 输出按字符排序，保证同样输入得到同样字符串（便于比对与排查）。
        /// </remarks>
        private async Task<string?> CompactScopesAsync(string? scopes)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return scopes;
            }

            var items = scopes
                .Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (items.Any(x => x == "*"))
            {
                return "*";
            }

            var apis = await CollectApiItemsAsync();
            var available = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var api in apis)
            {
                var parts = api.Value.Split(':', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                if (!available.TryGetValue(parts[0], out var set))
                {
                    available[parts[0]] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                set.Add(parts[1]);
            }

            var wildcards = new List<string>();
            var others = new List<string>();
            var exact = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item.EndsWith('*'))
                {
                    wildcards.Add(item);
                    continue;
                }

                var parts = item.Split(':', 2);
                if (parts.Length == 2 && available.ContainsKey(parts[0]))
                {
                    if (!exact.TryGetValue(parts[0], out var set))
                    {
                        exact[parts[0]] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }

                    set.Add(parts[1]);
                }
                else
                {
                    others.Add(item);
                }
            }

            var merged = new List<string>();
            merged.AddRange(wildcards);
            merged.AddRange(others);

            foreach (var pair in exact)
            {
                if (wildcards.Contains(pair.Key + ":*", StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var actions = pair.Value;
                if (available.TryGetValue(pair.Key, out var all) && all.Count > 0 && all.All(actions.Contains))
                {
                    merged.Add(pair.Key + ":*");
                }
                else
                {
                    merged.AddRange(actions.Select(action => pair.Key + ":" + action));
                }
            }

            return string.Join(", ", merged.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>
        /// 到期时间统一成「本地时间」。
        /// </summary>
        /// <remarks>
        /// 接口调用方可能传 UTC（末尾带 Z），界面日期控件给的是「无时区」的本地日期；
        /// 库里存的是本地时间，混着比较会把「今天下午」误判成过去（DateTime 比较不看 Kind）。
        /// </remarks>
        private static DateTime? NormalizeExpireTime(DateTime? value)
        {
            if (!value.HasValue)
            {
                return null;
            }

            var time = value.Value;
            return time.Kind switch
            {
                DateTimeKind.Utc => time.ToLocalTime(),
                DateTimeKind.Unspecified => DateTime.SpecifyKind(time, DateTimeKind.Local),
                _ => time
            };
        }

        /// <summary>字段级校验</summary>
        private static (bool, string) ValidateFields(string? code, string? name, string? scopes, DateTime? expireTime, string? allowIps, bool platformScope)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return (false, "应用编码不能为空！");
            }

            if (code.Length > 20 || !CodeRegex.IsMatch(code))
            {
                return (false, "应用编码只能是 20 个字符以内的小写字母、数字、下划线和中划线，且以字母或数字开头！");
            }

            if (string.IsNullOrWhiteSpace(name) || name.Length > 20)
            {
                return (false, "应用名称不能为空且不超过 20 个字符！");
            }

            if (expireTime.HasValue && expireTime.Value <= DateTime.Now)
            {
                return (false, "到期时间必须晚于当前时间！");
            }

            if (!string.IsNullOrWhiteSpace(scopes))
            {
                if (scopes.Length > 2000)
                {
                    return (false, "接口范围过长（最多 2000 字符）：请把整模块选中改成「控制器:*」，或用通配范围。");
                }

                foreach (var item in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var scope = item.Trim();
                    if (!ScopeRegex.IsMatch(scope))
                    {
                        return (false, $"接口范围 {item} 格式不正确，应为 控制器:动作、控制器:*、* 或 /路径 前缀。");
                    }

                    // 平台 / 租户两套令牌不能互相授权：《平台令牌只能授权平台接口，租户令牌不能授权平台接口》
                    var controller = scope.Split(':', 2)[0];

                    // 定时任务标记例外：它表示「调度身份可以按任务配置调用全部业务接口」，
                    // 既不属于平台也不属于某个控制器，两套令牌都可能带它（实际只由调度宿主持有）。
                    if (string.Equals(scope, JobScope, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (controller == "*" || controller.StartsWith('/'))
                    {
                        continue;
                    }

                    var isPlatformApi = controller.StartsWith(PlatformControllerPrefix, StringComparison.OrdinalIgnoreCase);
                    if (isPlatformApi && !platformScope)
                    {
                        return (false, $"接口范围 {scope} 属于平台接口，租户令牌不能授权。");
                    }

                    if (!isPlatformApi && platformScope)
                    {
                        return (false, $"接口范围 {scope} 不是平台接口，平台令牌只能授权 {PlatformControllerPrefix}* 开头的平台接口。");
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(allowIps) && allowIps.Length > 500)
            {
                return (false, "允许来源 IP 过长（最多 500 字符）。");
            }

            return (true, "检查通过");
        }

        /// <summary>生成令牌明文 + 前缀 + 哈希</summary>
        private static string NewSecret(out string prefix, out string hash)
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            var body = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var token = TokenScheme + body;

            prefix = token.Length <= TokenScheme.Length + 8 ? token : token[..(TokenScheme.Length + 8)];
            hash = Sha256Hex(token);

            return token;
        }

        /// <summary>SHA-256 十六进制小写</summary>
        private static string Sha256Hex(string text)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        #endregion
    }

    /// <summary>
    /// 外部接口访问授权服务接口
    /// </summary>
    public interface ISysApiTokenService : IBaseServiceT<SysApiToken, SysApiTokenSaveDto, SysApiTokenOutDto, SysApiTokenSearchDto>
    {
        /// <summary>申请令牌（返回明文，仅一次）</summary>
        Task<SysApiTokenCreateResult> CreateAsync(SysApiTokenCreateRequest request);

        /// <summary>重新生成令牌</summary>
        Task<SysApiTokenCreateResult> RegenerateAsync(decimal id);

        /// <summary>启用 / 停用</summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);

        /// <summary>可授权的接口清单</summary>
        Task<List<SysApiScopeGroupDto>> GetAvailableApisAsync();

        /// <summary>可绑定的运行账号清单（平台令牌列平台用户，租户令牌列本租户用户）</summary>
        Task<List<SysApiTokenUserOptionDto>> GetRunUserOptionsAsync();

        /// <summary>单独绑定/解绑运行账号（空 = 解绑，沿用签发人）</summary>
        Task<bool> SetRunUserAsync(decimal id, string? runUserCode);

        /// <summary>校验令牌（鉴权链使用）</summary>
        Task<SysApiTokenAuthInfo?> ValidateTokenAsync(string rawToken);

        /// <summary>记录一次成功调用</summary>
        Task RecordUsageAsync(decimal tokenId);
    }
}
