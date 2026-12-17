using System.ComponentModel;
using System.Reflection;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）
    /// </summary>
    /// <remarks>
    /// 为什么单独一个类而不塞进 <c>DBInit.InitSysData</c>：那个方法发现“库里已有租户”就整体跳过，
    /// 老库升级上来永远补不到新种子。这里的每个方法都是“缺就插、有就跳过”，
    /// 启动时无条件跑一遍即可，不需要手工执行 SQL。
    /// </remarks>
    public static partial class DBSeedService
    {
        #region 类头与内置角色默认菜单权限（通用入口）

        /// <summary>定时任务服务（BaseCore.JobHost）应用的编码：租户与平台的「定时任务」菜单都挂在它下面。</summary>
        /// <remarks>SYS_APP 里这一行由 <c>DBInit.EnsureSysAppSeed</c> 幂等补齐，地址取 <c>JobHost:PublicUrl</c>。</remarks>
        public const string JobHostAppCode = "jobhost";

        /// <summary>打印服务（BaseCore.PrintHost）应用的编码：租户「打印服务」菜单挂在它下面。</summary>
        /// <remarks>SYS_APP 里这一行由 <c>DBInit.EnsureSysAppSeed</c> 幂等补齐，地址取 <c>PrintHost:PublicUrl</c>。</remarks>
        public const string PrintHostAppCode = "printhost";

        /// <summary>报表工作台（BaseCore.ReportHost）应用的编码：后台报表页的设计/新建/运行都跳到它下面。</summary>
        /// <remarks>
        /// SYS_APP 里这一行由 <c>DBInit.EnsureSysAppSeed</c> 幂等补齐，地址取 <c>ReportHost:PublicUrl</c>；
        /// 登录页带 <c>?app=reporthost</c> 走免登录桥时也按这个编码找地址。
        /// </remarks>
        public const string ReportHostAppCode = "reporthost";

        /// <summary>文件服务的对象存储（MinIO，S3 兼容）在「应用配置」里的编码：改地址不用登服务器改 appsettings。</summary>
        /// <remarks>
        /// 它不是「前端应用」、也没有菜单挂在它下面：这一行只是把 MinIO 的访问地址放进后台「应用配置」页面。
        /// 文件服务读地址时「库优先、appsettings 的 <c>FileStorage:Minio:Endpoint</c> 兜底」
        /// （见 <c>MinioEndpointResolver</c>）；库里的行删掉/停用就自动回落配置。
        /// </remarks>
        public const string MinioAppCode = "minio";

        /// <summary>平台内置角色默认菜单（按角色编码）</summary>
        /// <remarks>
        /// <para>
        /// 平台侧权限码来自 <c>PLAT_ROLE_PERMISSION</c> → <c>PLAT_MENU.PermissionCode</c>（见
        /// <c>LoginPermissionCache.RefreshByPlatRoleAsync</c>），所以“角色能看到什么、能点哪颗按钮”
        /// 必须同时出现在下面两个清单里：<c>MenuCodes</c> 决定左导航（分组 / 页签 / 首页），
        /// <c>PermissionCodes</c> 决定接口放行（按钮节点）。
        /// </para>
        /// <para>
        /// 内置角色（<c>DBInit.InitPlatRole</c>）只有三个：<c>SuperAdmin</c>（直通，不在这里）、
        /// <c>AUDITOR</c> 审计员、<c>OPERATOR</c> 运营人员。两个非超管角色的口径：
        /// </para>
        /// <list type="bullet">
        /// <item>审计员 = 只读全平台 + 租户审核（通过 / 驳回）。日志、运维、基础数据都只看不动。</item>
        /// <item>运营人员 = 租户全生命周期 + 「基础数据」（出厂模板）维护 + 平台配置里的界面品牌/垃圾站运维
        /// + 消息中心维护 + 运维只读；<b>不给</b>平台角色/平台菜单/平台管理员/接口令牌，
        /// 也<b>不给</b>单点登录、登录验证码这类安全开关（越权一次就是全平台被改）。</item>
        /// </list>
        /// <para>
        /// 之前这里只覆盖了租户管理三个节点，平台角色进「基础数据 / 日志管理 / 运维管理 / 消息中心」
        /// 全是 403 且授权弹窗里勾不到——补菜单按钮（<c>PlatformPermissionSeeds</c>）的同时补这两份种子。
        /// </para>
        /// </remarks>
        private static readonly Dictionary<string, (string[] MenuCodes, string[] PermissionCodes)> PlatRoleSeeds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["AUDITOR"] = (
                new[]
                {
                    // 租户管理（审核是审计员的职责，保留历史授权）
                    "plat_home", "plat_tenant", "plat_tenant_list", "plat_tenant_audit",
                    // 日志管理（平台操作日志 / 令牌日志 / 任务执行日志 / 消息发送日志 / 流水号日志）
                    "plat_log", "plat_operation_log", "plat_api_log", "plat_ops_job_log", "plat_msg_log",
                    "plat_number_log",
                    // 运维管理（只读视角）
                    "plat_ops", "plat_ops_job", "plat_ops_online", "plat_ops_file", "plat_ops_print",
                    // 基础数据 9 个页签（模板租户数据，只读）
                    "plat_basedata", "plat_basedata_config", "plat_basedata_tenant_config",
                    "plat_basedata_param", "plat_basedata_import", "plat_basedata_menu",
                    "plat_basedata_role", "plat_basedata_number", "plat_basedata_app", "plat_bd_org",
                    // 平台管理里的只读页签（含平台自己的流水号规则）
                    "plat_sys", "plat_config", "plat_app", "plat_join_demo", "plat_number_rule",
                    // 消息中心
                    "plat_msg", "plat_msg_template", "plat_msg_subscription"
                },
                new[]
                {
                    "plat_tenant:list", "plat_tenant:audit", "plat_tenant:reject",
                    // 日志与运维：只有查询 / 查看，不给删除、不给强制下线
                    "plat_operation_log:list", "plat_api_access_log:list",
                    "plat_job:list", "plat_job_log:list", "ui_online_user:list", "file:list",
                    // 平台「运维管理 → 打印模板」：跨租户只读（设计与复制属于写动作，审计员不给）
                    "sys_print_template:list",
                    // 平台自己的流水号：规则只看，日志只看（删除留给超管）
                    "plat_number_rule:list", "plat_number_log:list",
                    // 基础数据：每个页签的「查询」（含页面的数据来源：数据字典左树、导入配置明细网格）
                    "sys_config:list", "sys_tenant_config:list", "sys_param:list",
                    "sys_import_config:list", "sys_menu:list", "sys_role:list",
                    "sys_param_type:list", "sys_import_config_field:list",
                    "sys_number_rule:list", "sys_app:list", "sys_org:list",
                    // 平台配置 / 联表演示 / 消息中心：只读
                    "plat_config:list", "ui_join_demo:list",
                    "ui_message_template:list", "ui_message_channel:list",
                    "ui_message_subscription:list", "ui_message_log:list"
                }),
            ["OPERATOR"] = (
                new[]
                {
                    "plat_home", "plat_tenant", "plat_tenant_list", "plat_tenant_audit",
                    // 基础数据：运营人员维护出厂模板（页签 + 按钮都要能勾）
                    "plat_basedata", "plat_basedata_config", "plat_basedata_tenant_config",
                    "plat_basedata_param", "plat_basedata_import", "plat_basedata_menu",
                    "plat_basedata_role", "plat_basedata_number", "plat_basedata_app", "plat_bd_org",
                    // 平台配置（品牌 / 垃圾站）、平台应用配置、联表演示、平台自己的流水号规则
                    "plat_sys", "plat_config", "plat_app", "plat_join_demo", "plat_number_rule",
                    // 运维管理（定时任务 / 在线用户 / 文件管理 / 打印模板）
                    "plat_ops", "plat_ops_job", "plat_ops_job_log", "plat_ops_online", "plat_ops_file",
                    "plat_ops_print",
                    // 日志管理（只读）
                    "plat_log", "plat_operation_log", "plat_api_log", "plat_msg_log", "plat_number_log",
                    // 消息中心（模板 / 订阅 / 发送日志维护）
                    "plat_msg", "plat_msg_template", "plat_msg_subscription"
                },
                new[]
                {
                    // 租户全生命周期
                    "plat_tenant:list", "plat_tenant:add", "plat_tenant:upd", "plat_tenant:del",
                    "plat_tenant:audit", "plat_tenant:reject", "plat_tenant:disable", "plat_tenant:enable", "plat_tenant:expire",
                    // 开通租户时要选「所属物料行业」，表单的行业下拉会调公共数据的行业列表接口；
                    // 只给查询、不给公共数据维护权限（那是超管的活）。审计员不建租户，不需要这个码。
                    "plat_material_industry:list",
                    // 基础数据（模板租户）：系统配置 / 租户配置 / 数据字典 / 导入配置 / 租户菜单 / 租户角色 / 流水号 / 组织
                    "sys_config:list", "sys_config:add", "sys_config:upd", "sys_config:del",
                    "sys_tenant_config:list", "sys_tenant_config:upd",
                    "sys_param:list", "sys_param:add", "sys_param:upd", "sys_param:del",
                    "sys_param:template", "sys_param:export", "sys_param:import",
                    "sys_import_config:list", "sys_import_config:add", "sys_import_config:upd", "sys_import_config:del",
                    "sys_import_config:template", "sys_import_config:export", "sys_import_config:import",
                    // 这两组是「数据字典左树」「导入配置明细网格」的子控制器码（页面上没有按钮控件，
                    // 但接口要过权限码校验）：不给就是点开页面 403，授权弹窗里也勾不到。
                    "sys_param_type:list", "sys_param_type:add", "sys_param_type:upd", "sys_param_type:del",
                    "sys_import_config_field:list", "sys_import_config_field:add",
                    "sys_import_config_field:upd", "sys_import_config_field:del",
                    "sys_menu:list", "sys_menu:add", "sys_menu:upd", "sys_menu:del",
                    "sys_menu:template", "sys_menu:export", "sys_menu:import", "sys_menu:setstatus",
                    "sys_role:list", "sys_role:add", "sys_role:upd", "sys_role:del",
                    "sys_number_rule:list", "sys_number_rule:add", "sys_number_rule:upd", "sys_number_rule:del",
                    "sys_number_rule:preview", "sys_number_rule:generate",
                    // 平台自己的流水号（维护 + 取号）；日志只读，删除留超管
                    "plat_number_rule:list", "plat_number_rule:add", "plat_number_rule:upd", "plat_number_rule:del",
                    "plat_number_rule:preview", "plat_number_rule:generate", "plat_number_log:list",
                    "sys_org:list", "sys_org:add", "sys_org:upd", "sys_org:del",
                    // 平台配置：界面品牌 + 垃圾站运维（单点登录 / 登录验证码留给超管）
                    "plat_config:list", "plat_config:upd", "plat_config:brand",
                    "ui_recycle:status", "ui_recycle:list", "ui_recycle:restore",
                    "ui_recycle:purge", "ui_recycle:setenabled", "ui_recycle:export",
                    // 平台应用配置（local / jobhost / printhost / reporthost 清单）与联表演示
                    "sys_app:list", "sys_app:add", "sys_app:upd", "sys_app:del",
                    "ui_join_demo:list",
                    // 运维：任务与在线用户（可以踢人）、文件、日志只读
                    "plat_job:list", "plat_job_log:list",
                    "ui_online_user:list", "ui_online_user:kick",
                    "file:list", "file:upload", "file:del",
                    // 打印模板（跨租户）：设计与复制属于运维动作，运营人员可维护
                    "sys_print_template:list", "sys_print_template:add",
                    "sys_print_template:upd", "sys_print_template:del",
                    "plat_operation_log:list", "plat_api_access_log:list",
                    // 消息中心：模板 / 渠道 / 订阅维护 + 发送日志（含重试）
                    "ui_message_template:list", "ui_message_template:add", "ui_message_template:upd", "ui_message_template:del",
                    "ui_message_channel:list", "ui_message_channel:upd",
                    "ui_message_subscription:list", "ui_message_subscription:add",
                    "ui_message_subscription:upd", "ui_message_subscription:del",
                    "ui_message_log:list", "ui_message_log:upd"
                })
        };

        /// <summary>
        /// 补齐平台内置角色（审计员 / 运营人员）的默认菜单权限
        /// </summary>
        public static void EnsurePlatformRolePermissions(ISqlSugarClient db)
        {
            var roles = db.Queryable<PlatRole>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && !x.IsSuperAdmin)
                .ToList();

            if (roles.Count == 0)
            {
                return;
            }

            foreach (var role in roles)
            {
                if (!PlatRoleSeeds.TryGetValue(role.Code ?? string.Empty, out var seed))
                {
                    continue;
                }

                var menuIds = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.Code != null && seed.MenuCodes.Contains(x.Code))
                    .Select(x => x.Id)
                    .ToList();

                var permissionIds = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.PermissionCode != null && seed.PermissionCodes.Contains(x.PermissionCode))
                    .Select(x => x.Id)
                    .ToList();

                GrantPlatMenus(db, role.Id, menuIds.Concat(permissionIds).Distinct().ToList(), role.Code ?? "PLATFORM");
            }
        }

        /// <summary>
        /// 给所有「有菜单副本」的租户补一遍内置「访客 / 普通用户」角色的只读授权（幂等）
        /// </summary>
        /// <remarks>
        /// 之前只给默认租户（<c>DBConfigHelper.DefaultCode</c>）补：新开租户的「访客」角色一条授权都没有，
        /// 访客登录后左侧导航是空的、首页也是空白，看起来像“租户建坏了”。
        /// 这里按 <c>SYS_MENU.TenantId</c> 去重出作用域（不凭空给没有菜单副本的租户造授权）。
        /// </remarks>
        public static int EnsureAllTenantGuestPermissions(ISqlSugarClient db, decimal operatorId)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_MENU", false))
            {
                return 0;
            }

            var scopes = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var added = 0;
            foreach (var tenantId in scopes)
            {
                added += EnsureGuestPermissions(db, tenantId, operatorId);
            }

            return added;
        }

        /// <summary>
        /// 补齐租户内置「访客」角色在指定租户下的只读权限（全部菜单 + 页签 + 只读按钮）
        /// </summary>
        /// <remarks>
        /// 租户角色的权限行必须带租户归属：内置角色本身是全局的（TenantId 为空），
        /// 但每个租户的菜单是各自一套，所以“访客能看什么”要按租户各存一份。
        /// </remarks>
        public static int EnsureGuestPermissions(ISqlSugarClient db, string tenantId, decimal operatorId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return 0;
            }

            var guest = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.IsSys && !x.IsSuperAdmin)
                .Where(x => x.Name == "普通用户" || x.Name == "访客")
                .First();

            if (guest is null)
            {
                // 没有内置访客角色就按“租户自建角色”兜底：该租户下的访客角色名
                guest = db.Queryable<SysRole>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted && x.TenantId == tenantId && (x.Name == "访客" || x.Name == "普通用户"))
                    .First();
            }

            if (guest is null)
            {
                return 0;
            }

            // 访客 = 首页 + 所有菜单/页签 + 只读（list）按钮
            var menus = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId)
                .ToList();

            var readable = menus
                .Where(x => x.Type != SysMenuEnum.Button || string.Equals(x.PermissionCode, $"{PrefixOf(x.PermissionCode)}:list", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Id)
                .ToList();

            return GrantSysMenus(db, guest.Id, readable, tenantId, operatorId);
        }

        /// <summary>取权限码的前缀（sys_user:list → sys_user）</summary>
        private static string PrefixOf(string? permissionCode)
        {
            if (string.IsNullOrWhiteSpace(permissionCode))
            {
                return string.Empty;
            }

            var index = permissionCode.IndexOf(':');
            return index > 0 ? permissionCode[..index] : permissionCode;
        }

        private static int GrantSysMenus(ISqlSugarClient db, decimal roleId, IReadOnlyCollection<decimal> menuIds, string tenantId, decimal operatorId)
        {
            if (menuIds.Count == 0)
            {
                return 0;
            }

            var granted = db.Queryable<SysRolePermission>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.MstId == roleId && x.TenantId == tenantId)
                .Select(x => x.MenuId)
                .ToList()
                .ToHashSet();

            var added = 0;
            foreach (var menuId in menuIds.Where(x => !granted.Contains(x)))
            {
                db.Insertable(new SysRolePermission
                {
                    Id = YitIdHelper.NextId(),
                    MstId = roleId,
                    MenuId = menuId,
                    TenantId = tenantId,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                added++;
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐内置角色权限：角色 {roleId} @ {tenantId} +{added} 条", "DBSeed");
            }

            return added;
        }

        private static void GrantPlatMenus(ISqlSugarClient db, decimal roleId, IReadOnlyCollection<decimal> menuIds, string tenantCode)
        {
            if (menuIds.Count == 0)
            {
                return;
            }

            var granted = db.Queryable<PlatRolePermission>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.MstId == roleId)
                .Select(x => x.MenuId)
                .ToList()
                .ToHashSet();

            var added = 0;
            foreach (var menuId in menuIds.Where(x => !granted.Contains(x)))
            {
                db.Insertable(new PlatRolePermission
                {
                    Id = YitIdHelper.NextId(),
                    MstId = roleId,
                    MenuId = menuId,
                    TenantId = "PLATFORM",
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                }).ExecuteCommand();

                added++;
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台内置角色权限：{tenantCode}（角色 {roleId}）+{added} 条", "DBSeed");
            }
        }

        #endregion
    }
}
