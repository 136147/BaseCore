using System;
using System.Collections.Generic;
using System.Text;
using Furion;
using Furion.FriendlyException;
using LogHelper;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// SysTenant服务
    /// </summary>
    public class SysTenantService : BaseServiceT<SysTenant, SysTenantSaveDto, SysTenantOutDto, SysTenantSearchDto>, ISysTenantService
    {
        /// <summary>
        /// 租户信息接口是唯一允许改写 <c>TenantId</c> 的入口
        /// </summary>
        /// <remarks>
        /// 其余所有服务的 Upd/UpdAsync 都会忽略 <c>TenantId</c>，防止请求体把数据搬到别的租户下；
        /// 租户自身记录的归属列需要由租户管理接口维护，这里放行。
        /// </remarks>
        protected override bool AllowTenantColumnUpdate => true;

        /// <summary>
        /// 新增租户时以服务层设定的归属为准（<c>TenantId = Code</c>），不让平台管理员的 PLATFORM 上下文覆盖
        /// </summary>
        /// <remarks>
        /// 与 <see cref="AllowTenantColumnUpdate"/> 配套：租户表自己的归属列就是租户编码本身，
        /// 一旦被写成 PLATFORM，按归属列查（登录、删除校验、租户列表）都会错判。
        /// </remarks>
        protected override bool AllowTenantColumnOnAdd => true;

        /// <summary>
        /// 租户通知一律投到平台身份（<c>PLATFORM</c>）
        /// </summary>
        /// <remarks>
        /// 租户行的 <c>TenantId</c> 就是租户自己的编码（<c>TenantId = Code</c>），不是「归属」。
        /// 审核/启停通知的订阅人全是平台管理员，订阅主表的 <c>TenantId</c> 是 <c>PLATFORM</c>；
        /// 拿实体上的 <c>TenantId</c> 发通知会投到新租户名下，分发时「没有匹配的收件人」被直接丢弃。
        /// </remarks>
        protected override string? NotificationTenantId(BaseEntity? data) => DBSeedService.MessagePlatformTenant;

        /// <summary>
        /// 通知的动作码按<b>入口</b>区分：平台端租户列表是 <c>plat_tenant:add|upd|del</c>，
        /// 租户资料页是 <c>sys_tenant:*</c>。
        /// </summary>
        /// <remarks>
        /// 消息模板与订阅都按「菜单按钮权限码」绑定动作，而服务名推导只能得出 <c>sys_tenant:*</c>；
        /// 平台管理员在「消息模板」里选的是 <c>plat_tenant:del</c> 这类平台菜单按钮，
        /// 若仍按服务名发 <c>sys_tenant:del</c>，动作码对不上 → 模板匹配不到、订阅人收不到通知
        /// （2026-11-14「平台租户列表删除租户不触发通知」就是这个原因）。
        /// 启停/审核走 <see cref="ChangeTenantStatusAsync"/>，那里本来就显式发 <c>plat_tenant:{action}</c>。
        /// </remarks>
        protected override string NotificationActionCode(string action)
        {
            var controller = App.HttpContext?.Request.RouteValues["controller"]?.ToString();
            var isPlatformEntry = string.Equals(controller, "PlatTenant", StringComparison.OrdinalIgnoreCase);
            return $"{(isPlatformEntry ? "plat_tenant" : "sys_tenant")}:{action}";
        }

        public SysTenantService()
        {

        }

        /// <summary>
        /// 新增租户前：
        /// 1. 编码/名称必填、编码统一大写、编码唯一（唯一索引本来就建在 Code+TenantId 上）；
        /// 2. 状态一律强制「待审核」——新增只是提交开通申请，必须由平台管理员在「租户审核」页审核通过后才启用；
        /// 3. 到期时间只有一条线（<see cref="SysTenant.ExpireTime"/>），试用开始/结束两个历史列不再写入。
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysTenantSaveDto data)
        {
            var error = await NormalizeAsync(data, isAdd: true);
            if (error is not null)
            {
                return (false, error);
            }

            // 不信任请求体里的状态：新增表单本来就没有状态字段，这里再兜一次底，
            // 防止直接调接口塞 status=1 绕过审核（原来模型默认值是「启用」，新租户直接就能登录）。
            data.Status = SysTenantEnum.WaitAudit;

            // 试用期两个列已弃用：到期统一由 ExpireTime 表达，新增时不写入这两个列
            data.TrialStartTime = null;
            data.TrialEndTime = null;

            // 到期时间留给「审核通过」那一步再补（通过时没填就按一年补齐），这里不预先造日期；
            // 勾了「永久有效」则明确清空，避免出现“永久有效 + 某个到期日”两条矛盾信息。
            if (data.IsPermanent)
            {
                data.ExpireTime = null;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 新增租户后的通知不再在这里写死：框架的 <c>BaseServiceT</c> 通用钩子会把
        /// 「<c>sys_tenant:add</c>」动作与实体参数（{data}）直接投进消息中心发件箱。
        /// 模板（<c>msg.tenant.audit</c>）在「消息模板」页绑这个按钮动作即可，
        /// 订阅了该模板的平台用户会按各自渠道收到通知；业务代码不关心主题与模板编号。
        /// </summary>
        protected override Task<(bool, string)> AddCheckAfter(SysTenantSaveDto data)
            => Task.FromResult((true, "检查通过"));

        /// <summary>
        /// 修改/审核租户前：
        /// 1. 编码不可与其它租户重复；
        /// 2. 审核通过（启用 / 试用中）时若没填到期时间，按试用 30 天 / 正式 1 年自动补齐，避免“永久免费”；
        /// 3. 禁用/过期必须留下原因，方便租户侧看到为什么登不进来。
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysTenantSaveDto data)
        {
            // 框架的 Upd 是“补丁语义”——没传的字符串列是 null、枚举列是默认值。
            // 所以先把没传的编码/名称/状态用库里的值补回来，否则只改个联系人的请求会被判成“编码为空”，
            // 也会把租户状态悄悄打回“待审核”。
            var existing = await Db.Queryable<SysTenant>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (existing is null)
            {
                return (false, "租户不存在或已删除！");
            }

            data.Code = string.IsNullOrWhiteSpace(data.Code) ? existing.Code : data.Code;
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? existing.Name : data.Name;
            if (data.Status == default && existing.Status != default)
            {
                data.Status = existing.Status;
            }

            // 租户侧（非平台管理员）只能维护自己的联系方式与备注：
            // 状态、到期时间、数据库类型/连接串、主机、区域编码、编码都属于“开通信息”，只有平台管理员能改。
            // 没有这道守卫的话，待审核租户的管理员可以把 Status 从 0（待审核）改成 1（启用）——等于自己审核自己通过。
            // 内置模板租户（SYS_TENANT.IsSystem，如 BASEDATA）：状态和有效期由系统托管——
            // 它是新租户初始化的来源，一旦被改期/停用，后续审核通过的新租户会一起缺数据。
            // 所以这里直接强制回写「永久有效」，而不是报错（编辑联系人/备注等操作仍然可用）。
            if (existing.IsSystem)
            {
                if (data.Status != existing.Status)
                {
                    return (false, "系统内置模板租户不允许变更状态！");
                }

                data.IsPermanent = true;
                data.ExpireTime = null;
            }

            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                if (data.Status != existing.Status)
                {
                    return (false, "租户状态只能由平台管理员修改！");
                }

                if (data.ExpireTime is not null && data.ExpireTime != existing.ExpireTime)
                {
                    return (false, "租户到期时间只能由平台管理员修改！");
                }

                if (data.IsPermanent != existing.IsPermanent)
                {
                    return (false, "是否永久有效只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.Code) && !string.Equals(data.Code, existing.Code, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "租户编码只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.DbType) && !string.Equals(data.DbType, existing.DbType, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "数据库类型只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.DbConnectionString)
                    && !string.Equals(data.DbConnectionString, existing.DbConnectionString, StringComparison.Ordinal))
                {
                    return (false, "数据库连接串只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.Host) && !string.Equals(data.Host, existing.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "独立域名只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.RegionCode) && !string.Equals(data.RegionCode, existing.RegionCode, StringComparison.Ordinal))
                {
                    return (false, "区域编码只能由平台管理员修改！");
                }

                if (!string.IsNullOrWhiteSpace(data.MaterialIndustryCode)
                    && !string.Equals(data.MaterialIndustryCode, existing.MaterialIndustryCode, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "所属物料行业只能由平台管理员修改！");
                }
            }

            var error = await NormalizeAsync(data, isAdd: false);
            if (error is not null)
            {
                return (false, error);
            }

            switch (data.Status)
            {
                case SysTenantEnum.Enabled when !data.IsPermanent && data.ExpireTime is null:
                    data.ExpireTime = DateTime.Now.AddYears(1);
                    break;

                case SysTenantEnum.Trial when !data.IsPermanent && data.ExpireTime is null:
                    // 试用中与启用共用同一个到期字段：试用结束时间就是到期时间，默认 30 天
                    data.ExpireTime = DateTime.Now.AddDays(30);
                    data.TrialStartTime = null;
                    data.TrialEndTime = null;
                    break;

                case SysTenantEnum.Rejected or SysTenantEnum.Disabled or SysTenantEnum.Expired or SysTenantEnum.Cancelled
                    when string.IsNullOrWhiteSpace(data.StatusReason):
                    return (false, "驳回/禁用/过期/注销租户必须填写原因！");
            }

            // 永久有效的租户不保留到期时间：留着会让列表/详情出现“永久有效 + 2027-xx-xx”两条互相矛盾的信息
            if (data.IsPermanent)
            {
                data.ExpireTime = null;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 删除租户前：PLATFORM 自身租户不允许删除；「启用」状态的租户也不允许删除（先禁用再删）。
        /// </summary>
        /// <remarks>
        /// 1. PLATFORM 不能用 TenantId == "PLATFORM" 判断——平台管理员新建的租户其 TenantId 列就是 PLATFORM，会全部判成不可删；
        /// 2. 启用状态有正在使用的账号、基础数据与会话，直接删会把用户挡在登录页外并留下孤儿数据；
        ///    界面（Plat/Tenant.razor 的 RowDeletable）会先把按钮置灰，这里挡住直接调接口的人。
        /// </remarks>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var rows = await Db.Queryable<SysTenant>()
                .NotDel()
                .Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Code, x.Status })
                .ToListAsync();

            if (rows.Any(x => x.Code == "PLATFORM"))
            {
                return (false, "平台自身租户不允许删除！");
            }

            if (rows.Any(x => x.Status == SysTenantEnum.Enabled))
            {
                return (false, "启用状态的租户不允许删除，请先禁用该租户！");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 租户字段规范化 + 编码唯一性校验
        /// </summary>
        private async Task<string?> NormalizeAsync(SysTenantSaveDto data, bool isAdd)
        {
            data.Code = data.Code?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return "租户编码不能为空！";
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                return "租户名称不能为空！";
            }

            if (string.IsNullOrWhiteSpace(data.DbType))
            {
                data.DbType = "PostgreSQL";
            }

            // 租户所属物料行业：存公共数据里的行业编码（PLAT_MATERIAL_INDUSTRY.CODE，统一大写）。
            // 空 = 未指定（不按行业过滤）；选中时校验编码真实存在，且行业没被停用——
            // 存一个查不到的编码，租户侧按行业过滤时只会得到空列表，排查成本比在保存时拦下来高得多。
            // 「没装公共数据模块」的部署（老库 / 精简版）里行业表可能不存在，这时跳过校验，
            // 不能因为一张可选模块的表不在就连租户都建不了。
            data.MaterialIndustryCode = string.IsNullOrWhiteSpace(data.MaterialIndustryCode)
                ? null
                : data.MaterialIndustryCode.Trim().ToUpperInvariant();
            if (data.MaterialIndustryCode is not null && Db.DbMaintenance.IsAnyTable("PLAT_MATERIAL_INDUSTRY", false))
            {
                var industry = await Db.Queryable<PlatMaterialIndustry>().NotDel()
                    .Where(x => x.Code == data.MaterialIndustryCode)
                    .Select(x => new { x.Name, x.IsEnabled })
                    .FirstAsync();
                if (industry is null)
                {
                    return $"物料行业 {data.MaterialIndustryCode} 不存在，请先在「公共数据 · 物料行业」里维护！";
                }

                if (!industry.IsEnabled)
                {
                    return $"物料行业「{industry.Name}」已停用，不能指定为租户行业！";
                }
            }

            // 注意：租户表自己的 TenantId 列就是租户编码本身（DBInit 用 DefOrg 标记），保持两者一致
            if (string.IsNullOrWhiteSpace(data.TenantId))
            {
                data.TenantId = data.Code;
            }

            // 编码唯一忽略大小写：编码统一存大写，历史上可能存在大小写混合的存量行
            var codes = isAdd
                ? await Db.Queryable<SysTenant>().NotDel().Select(x => x.Code).ToListAsync()
                : await Db.Queryable<SysTenant>().NotDel().Where(x => x.Id != data.Id).Select(x => x.Code).ToListAsync();
            var duplicated = codes.Any(code => string.Equals((code ?? string.Empty).Trim(), data.Code, StringComparison.OrdinalIgnoreCase));

            return duplicated ? $"租户编码 {data.Code} 已存在！" : null;
        }

        /// <summary>
        /// 获取启用租户信息
        /// </summary>
        /// <param name="tenantId">租户编码（优先），兼容历史上按归属列传入的调用</param>
        /// <returns></returns>
        /// <remarks>
        /// 为什么先按 Code 再按 TenantId：平台管理员新建租户时，插入路径曾把归属列写成其自身租户（PLATFORM），
        /// 存量数据里 HH / GA 等租户的 TenantId 列不等于自身编码；只按 TenantId 查会查不到，
        /// 登录就会走到 <c>AuthService</c> 的「无效登录信息！」分支（账号密码其实是对的）。
        /// 改成以 Code 为准后，存量行不必回填也能登录；TenantId 分支保留只为兼容旧调用与全量回填前的老数据。
        /// </remarks>
        public async Task<SysTenantOutDto> GetByTenantId(string? tenantId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return null;
            }

            var code = tenantId.Trim().ToUpperInvariant();

            var byCode = await Db.Queryable<SysTenant>()
                .NotDel()
                .Where(x => x.Code != null && x.Code.ToUpper() == code)
                .Select(x => new SysTenantOutDto
                {
                    Id = x.Id.SelectAll(),
                })
                .FirstAsync();

            if (byCode is not null)
            {
                return byCode;
            }

            return await Db.Queryable<SysTenant>()
                .NotDel()
                .Where(x => x.TenantId == tenantId)
                .Select(x => new SysTenantOutDto
                {
                    Id = x.Id.SelectAll(),
                })
                .FirstAsync();
        }

        /// <summary>
        /// 租户状态流转（审核通过 / 禁用 / 重新启用 / 续期）
        /// </summary>
        /// <remarks>
        /// 为什么不复用框架的 Upd：<c>SysTenantEnum.WaitAudit == 0 == default</c>，
        /// <see cref="UpdCheckBeforeAsync"/> 为了“没传就别乱改”会把 0 当成缺省值用旧值覆盖，
        /// 于是“已禁用 → 待审核”这种明确要求传 0 的流转永远改不动。
        /// 这里用独立入口显式表达“目标状态”，并顺带处理有效期与原因校验、以及审核通过后的租户初始化。
        /// </remarks>
        public async Task<bool> ChangeTenantStatusAsync(TenantStatusDto data)
        {
            EnsurePlatformIdentity();

            var tenant = await Db.Queryable<SysTenant>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (tenant is null)
            {
                throw Oops.Err(404, "租户不存在，或已被删除");
            }

            if (tenant.IsSystem)
            {
                throw Oops.Err(400, "系统内置模板租户不允许变更状态");
            }

            if (tenant.Code == "PLATFORM")
            {
                throw Oops.Err(400, "平台自身租户不允许变更状态");
            }

            var target = data.Status;
            var reason = data.StatusReason?.Trim();
            // 永久有效：弹窗里勾了就用勾的，没传（null）就沿用库里的值——
            // 否则“只按一下禁用/有效期”就会把永久有效的租户悄悄改回“一年后到期”
            var permanent = data.IsPermanent ?? tenant.IsPermanent;

            switch (target)
            {
                case SysTenantEnum.Rejected or SysTenantEnum.Disabled or SysTenantEnum.Expired or SysTenantEnum.Cancelled
                    when string.IsNullOrWhiteSpace(reason):
                    throw Oops.Err(400, "驳回/禁用/过期/注销租户必须填写原因");

                case SysTenantEnum.Enabled when !permanent && data.ExpireTime is null && tenant.ExpireTime is null:
                    throw Oops.Err(400, "启用租户必须设置有效期");

                case SysTenantEnum.Trial when !permanent && data.ExpireTime is null && tenant.ExpireTime is null:
                    throw Oops.Err(400, "试用中的租户必须设置到期时间");
            }

            var updated = new SysTenant
            {
                Id = tenant.Id,
                Status = target,
                StatusReason = reason,
                IsPermanent = permanent,
                UpdatedId = UserContextService.UserId,
            };

            if (target == SysTenantEnum.Enabled)
            {
                // 永久有效时不写到期时间（库里留空，界面显示「永久有效」）；
                // 取消勾选时如果原来没日期，仍然按一年补齐，避免变成“永久免费”。
                updated.ExpireTime = permanent
                    ? null
                    : data.ExpireTime ?? tenant.ExpireTime ?? DateTime.Now.AddYears(1);
            }
            else if (target == SysTenantEnum.Trial)
            {
                // 试用中与启用共用同一个到期字段：试用结束 = 到期时间，没填就按 30 天补齐（不再写试用开始/结束两个历史列）
                updated.ExpireTime = permanent
                    ? null
                    : data.ExpireTime ?? tenant.ExpireTime ?? DateTime.Now.AddDays(30);
            }

            // 只更新这几个列，其余资料（名称/联系人/备注等）保持库里的值；
            // 试用开始/结束两个历史列已弃用，不在更新列表里（不再写入）
            await Db.Updateable(updated)
                .UpdateColumns(x => new { x.Status, x.StatusReason, x.ExpireTime, x.IsPermanent, x.UpdatedId })
                .ExecuteCommandAsync();

            // 审核通过（或重新启用）后补齐这套标准基础数据：菜单、系统配置、数据字典、导入配置，
            // 以及一个可登录的租户管理员账号。初始化本身是幂等的，重复启用不会重复插入。
            if (target == SysTenantEnum.Enabled)
            {
                await TenantInitService.InitializeAsync(DbNow, tenant.Code, UserContextService.UserId);
            }

            // 状态流转也要能触发消息通知：动作码还原成按钮权限码
            // （plat_tenant:audit / reject / disable / enable / expire），与界面上那颗按钮一一对应。
            // 消息模板只要绑对应动作码就能监听租户审核/启停，业务代码里不用再维护主题常量。
            var action = ResolveStatusAction(data.Action, tenant.Status, target);
            tenant.Status = target;
            tenant.StatusReason = reason;
            tenant.IsPermanent = permanent;
            if (updated.ExpireTime is not null)
            {
                tenant.ExpireTime = updated.ExpireTime;
            }

            // 显式按平台菜单的按钮权限码入队（plat_tenant:xxx）：服务名推导出来是 sys_tenant:xxx，
            // 但平台身份在模板里能选到的按钮是 plat_tenant:xxx，两边必须一致才匹配得上。
            await NotifyMessageActionCodeAsync($"plat_tenant:{action}", action, tenant.Id, tenant);

            return true;
        }

        /// <summary>
        /// 把一次租户状态流转还原成按钮动作名（拼上服务前缀就是权限码，如 <c>plat_tenant:audit</c>）。
        /// </summary>
        /// <remarks>
        /// 界面上的五个按钮共用 <c>PlatTenant.SetStatus</c> 一个接口，服务端按「目标状态 + 原状态」反推动作；
        /// 调用方显式传了 <paramref name="action"/> 且属于已知动作时以它为准（审批流扩展动作时不用改这里）。
        /// </remarks>
        private static string ResolveStatusAction(string? action, SysTenantEnum from, SysTenantEnum to)
        {
            if (!string.IsNullOrWhiteSpace(action))
            {
                var explicitAction = action.Trim().ToLowerInvariant();
                if (explicitAction is "audit" or "reject" or "disable" or "enable" or "expire")
                {
                    return explicitAction;
                }
            }

            return to switch
            {
                SysTenantEnum.Rejected => "reject",
                SysTenantEnum.Disabled => "disable",
                // 只改有效期：目标状态就是当前状态
                _ when to == from => "expire",
                // 「启用」在界面上是回到待审核（0），审核通过才是启用（1）
                SysTenantEnum.WaitAudit => "enable",
                SysTenantEnum.Enabled => from == SysTenantEnum.WaitAudit ? "audit" : "enable",
                _ => "setstatus",
            };
        }

        /// <summary>
        /// 手动初始化租户基础数据（菜单 / 系统配置 / 数据字典 / 导入配置 + 管理员账号）
        /// </summary>
        /// <remarks>
        /// 审核通过时会自动初始化一次；这里留个手动入口，
        /// 用于“租户已经把基础数据删乱了需要重建”或者老租户升级后补数据。初始化幂等，重复执行只补缺。
        /// </remarks>
        public async Task<bool> InitializeBaseDataAsync(decimal tenantId)
        {
            EnsurePlatformIdentity();

            var tenant = await Db.Queryable<SysTenant>().NotDel().Where(x => x.Id == tenantId).FirstAsync();
            if (tenant is null)
            {
                throw Oops.Err(404, "租户不存在，或已被删除");
            }

            if (tenant.IsSystem)
            {
                throw Oops.Err(400, "系统内置模板租户本身就是数据来源，不需要初始化");
            }

            if (tenant.Code == "PLATFORM")
            {
                throw Oops.Err(400, "平台自身租户不需要初始化");
            }

            return await TenantInitService.InitializeAsync(DbNow, tenant.Code, UserContextService.UserId);
        }

        /// <summary>
        /// 修改租户名称（只改名称，编码/状态/有效期等开通信息一律不动）
        /// </summary>
        /// <remarks>
        /// 走独立入口而不是框架的 <c>Upd</c>：Upd 是补丁语义，请求体里能带的列太多，
        /// 界面只想改个名字却可能顺手把状态、到期时间一起写回去。这里显式只落 Name 一列。
        /// </remarks>
        public async Task<bool> RenameAsync(TenantRenameDto data)
        {
            EnsurePlatformIdentity();

            var name = data.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw Oops.Err(400, "租户名称不能为空");
            }

            if (name.Length > 20)
            {
                throw Oops.Err(400, "租户名称不能超过 20 个字符");
            }

            var tenant = await Db.Queryable<SysTenant>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (tenant is null)
            {
                throw Oops.Err(404, "租户不存在，或已被删除");
            }

            // 名称没变就不写库：避免无意义的 UpdatedTime/UpdatedId 变动
            if (string.Equals(tenant.Name, name, StringComparison.Ordinal))
            {
                return true;
            }

            await Db.Updateable<SysTenant>()
                .SetColumns(x => new SysTenant
                {
                    Name = name,
                    // DbNow 是当前库连接对象（SqlSugarProvider），不是时间；库里 UpdatedTime 由服务层显式给值
                    UpdatedTime = DateTime.Now,
                    UpdatedId = UserContextService.UserId,
                })
                .Where(x => x.Id == data.Id)
                .ExecuteCommandAsync();

            return true;
        }

        /// <summary>
        /// 只有平台管理员可以改租户状态（这几个接口是自定义动作名，框架的权限码校验不拦）
        /// </summary>
        private static void EnsurePlatformIdentity()
        {
            if (HttpContextHelper.UserId <= 0)
            {
                throw Oops.Err(401, "登录信息已失效，请重新登录");
            }

            var isPlatform = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatform)
            {
                throw Oops.Err(403, "只有平台管理员可以维护租户状态");
            }
        }

    }

    public interface ISysTenantService : IBaseServiceT<SysTenant, SysTenantSaveDto, SysTenantOutDto, SysTenantSearchDto>
    {
        /// <summary>
        /// 获取启用租户信息
        /// </summary>
        /// <param name="tenantId"></param>
        /// <returns></returns>
        Task<SysTenantOutDto> GetByTenantId(string? tenantId);

        /// <summary>
        /// 租户状态流转（审核通过 / 禁用 / 重新启用 / 续期）
        /// </summary>
        Task<bool> ChangeTenantStatusAsync(TenantStatusDto data);

        /// <summary>
        /// 手动初始化租户基础数据（幂等，只补缺）
        /// </summary>
        Task<bool> InitializeBaseDataAsync(decimal tenantId);

        /// <summary>
        /// 修改租户名称（只改名称，编码不可改）
        /// </summary>
        Task<bool> RenameAsync(TenantRenameDto data);

    }
}
