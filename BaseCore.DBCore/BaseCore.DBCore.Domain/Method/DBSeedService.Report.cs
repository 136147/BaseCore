using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）—— 报表管理菜单部分（partial）。
    /// </summary>
    /// <remarks>
    /// <para>报表是后加模块：新库由 <c>DBInit.InitSysMenu</c> / <c>InitPlatMenu</c> 之外的这段补齐，
    /// 老库升级上来时也只靠这里按 Code 幂等补页签。按钮不在这里建：
    /// 由 <c>DBInit.Menus.cs</c> 的 <c>SystemPermissionSeeds</c> / <c>PlatformPermissionSeeds</c>
    /// 按父页签 Code 挂（父页签必须先存在，所以本方法要排在 <c>EnsurePermissionMenus</c> 之前）。</para>
    /// <para>2026-11 起左侧导航只保留**一个**顶层「报表管理」分组，报表数据集 / 报表订阅 / 报表收藏都挂在它下面；
    /// 原来叫「报表管理」的列表页与分组重名，页签改名为「报表列表」以示区分
    /// （更早的版本把四个页签都放在顶层，这里会把它们连同分组一起改挂到分组下）。</para>
    /// <para><c>EnsureMenuRow</c> 只校正 Path / PermissionCode，**不会**改 MstId / Name，
    /// 所以「改挂父级」「改名」都要在这里单独 UPDATE。</para>
    /// </remarks>
    public static partial class DBSeedService
    {
        /// <summary>平台菜单所属租户编码（与 PLAT_MENU 其它种子一致）</summary>
        private const string ReportPlatformTenant = "PLATFORM";

        /// <summary>租户侧顶层分组编码</summary>
        private const string TenantReportGroupCode = "report_center";

        /// <summary>平台侧顶层分组编码</summary>
        private const string PlatformReportGroupCode = "plat_report_center";

        private const string ReportGroupName = "报表管理";

        /// <summary>列表页与分组重名，页签统一叫「报表列表」</summary>
        private const string ReportListTabName = "报表列表";

        /// <summary>租户侧报表页签：Code / 名称 / 路径 / 图标 / 排序（排序是分组内的顺序）</summary>
        private static readonly (string Code, string Name, string Path, string Icon, decimal OrderNo)[] TenantReportMenus =
        {
            ("sys_report", ReportListTabName, "/sys/report", "fa-solid fa-table-list", 1),
            ("sys_report_dataset", "报表数据集", "/sys/report-dataset", "fa-solid fa-database", 2),
            (
                "sys_report_custom", "自定义报表", "/sys/report-custom",
                "fa-solid fa-magnifying-glass-chart", 3),
            ("sys_report_subscription", "报表订阅", "/sys/report-subscription", "fa-solid fa-bell", 4),
            ("sys_report_favorite", "报表收藏", "/sys/report-favorite", "fa-solid fa-star", 5)
        };

        /// <summary>平台侧报表页签</summary>
        private static readonly (string Code, string Name, string Path, string Icon, decimal OrderNo)[] PlatformReportMenus =
        {
            ("plat_report", ReportListTabName, "/plat/report", "fa-solid fa-table-list", 1),
            ("plat_report_dataset", "报表数据集", "/plat/report-dataset", "fa-solid fa-database", 2),
            (
                "plat_report_custom", "自定义报表", "/plat/report-custom",
                "fa-solid fa-magnifying-glass-chart", 3),
            ("plat_report_subscription", "报表订阅", "/plat/report-subscription", "fa-solid fa-bell", 4),
            ("plat_report_favorite", "报表收藏", "/plat/report-favorite", "fa-solid fa-star", 5)
        };

        /// <summary>
        /// 补齐「报表管理」顶层分组与其下的四个页签，租户侧与平台侧都做，幂等。
        /// </summary>
        /// <remarks>
        /// 必须在 <c>EnsurePermissionMenus</c> 之前调用：两套按钮种子按父页签 Code 挂，
        /// 父行不存在时整条跳过，晚建一轮就要等下次重启才补得出按钮。
        /// </remarks>
        public static int EnsureReportMenus(ISqlSugarClient db)
        {
            var added = 0;

            if (db.DbMaintenance.IsAnyTable("SYS_MENU", false))
            {
                added += EnsureTenantReportMenus(db);
            }

            if (db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                added += EnsurePlatformReportMenus(db);
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐报表管理菜单 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>租户侧：建「报表管理」分组，并把四个报表页签挂到分组下。</summary>
        private static int EnsureTenantReportMenus(ISqlSugarClient db)
        {
            var menus = db.Queryable<SysMenu>().IgnoreAllFilters().ToList();

            // 作用域口径与 EnsureImportConfigMenu 一致：现有菜单里出现过的租户 + 租户表里的租户。
            var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tenantId in menus.Select(x => x.TenantId))
            {
                if (!string.IsNullOrWhiteSpace(tenantId))
                {
                    scopes.Add(tenantId!.Trim());
                }
            }

            if (db.DbMaintenance.IsAnyTable("SYS_TENANT", false))
            {
                foreach (var code in db.Queryable<SysTenant>().IgnoreAllFilters()
                             .Where(x => !x.IsDeleted)
                             .Select(x => x.Code)
                             .ToList())
                {
                    if (!string.IsNullOrWhiteSpace(code))
                    {
                        scopes.Add(code!.Trim());
                    }
                }
            }

            if (scopes.Count == 0)
            {
                return 0;
            }

            var nextId = GetNextMenuId(db, "sys_menu");
            var added = 0;

            foreach (var tenantId in scopes)
            {
                // 空租户不凭空造导航：至少要有一条未删菜单才补报表分组。
                var hasAnyMenu = menus.Any(x =>
                    !x.IsDeleted
                    && string.Equals((x.TenantId ?? string.Empty).Trim(), tenantId, StringComparison.OrdinalIgnoreCase));
                if (!hasAnyMenu)
                {
                    continue;
                }

                var group = EnsureMenuRow(db, menus, ref nextId, tenantId, 0, TenantReportGroupCode, ReportGroupName,
                    path: null, icon: "fa-solid fa-chart-column", SysMenuEnum.Menu, orderNo: 25,
                    permissionCode: null, description: "报表设计、运行、订阅与导出（顶层分组）", ref added);

                if (group.MstId != 0)
                {
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu { MstId = 0 })
                        .Where(x => x.Id == group.Id)
                        .ExecuteCommand();
                    group.MstId = 0;
                }

                var tabIds = new List<decimal>();
                foreach (var menu in TenantReportMenus)
                {
                    var tab = EnsureMenuRow(db, menus, ref nextId, tenantId, group.Id, menu.Code, menu.Name,
                        menu.Path, menu.Icon, SysMenuEnum.Tab, menu.OrderNo, null,
                        "报表设计、运行与导出", ref added);
                    tabIds.Add(tab.Id);

                    if (tab.MstId != group.Id)
                    {
                        // 更早的版本把页签放在顶层（MstId = 0），这里改挂到分组下
                        db.Updateable<SysMenu>()
                            .SetColumns(x => new SysMenu { MstId = group.Id })
                            .Where(x => x.Id == tab.Id)
                            .ExecuteCommand();
                        tab.MstId = group.Id;
                    }

                    // 旧数据里列表页也叫「报表管理」，与分组重名，统一改名
                    if (!string.Equals(tab.Name, menu.Name, StringComparison.Ordinal))
                    {
                        db.Updateable<SysMenu>()
                            .SetColumns(x => new SysMenu { Name = menu.Name })
                            .Where(x => x.Id == tab.Id)
                            .ExecuteCommand();
                        tab.Name = menu.Name;
                    }
                }
                GrantTenantReportGroup(db, tenantId, group.Id, tabIds);
            }

            return added;
        }

        /// <summary>
        /// 给「已经能看到任一报表页签」的租户角色补上顶层分组的授权。
        /// </summary>
        /// <remarks>
        /// 页签从顶层改挂到「报表管理」分组后，父行是新建的：角色的菜单授权里只有子页签、没有父行，
        /// 左侧导航按 MstId 组树时父行缺失，整个报表分组就不会出现。这里只补父行（只加不删），
        /// 不扩大任何角色对子页签/按钮的授权。
        /// </remarks>
        private static void GrantTenantReportGroup(
            ISqlSugarClient db, string tenantId, decimal groupId, List<decimal> tabIds)
        {
            if (tabIds.Count == 0 || !db.DbMaintenance.IsAnyTable("SYS_ROLE_PERMISSION", false))
            {
                return;
            }

            var roleIds = db.Queryable<SysRolePermission>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && tabIds.Contains(x.MenuId))
                .Select(x => x.MstId)
                .Distinct()
                .ToList();
            if (roleIds.Count == 0)
            {
                return;
            }

            var granted = db.Queryable<SysRolePermission>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.MenuId == groupId
                            && roleIds.Contains(x.MstId))
                .Select(x => x.MstId)
                .ToList()
                .ToHashSet();

            var count = 0;
            foreach (var roleId in roleIds.Where(x => !granted.Contains(x)))
            {
                db.Insertable(new SysRolePermission
                {
                    Id = YitIdHelper.NextId(),
                    MstId = roleId,
                    MenuId = groupId,
                    TenantId = tenantId,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1
                }).ExecuteCommand();
                count++;
            }

            if (count > 0)
            {
                LogSaveHelper.LogSysData($"租户 {tenantId} 报表管理分组授权 +{count} 个角色", "DBSeed");
            }
        }
        private static int EnsurePlatformReportMenus(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();

            var hasAnyMenu = menus.Any(x =>
                !x.IsDeleted
                && string.Equals((x.TenantId ?? string.Empty).Trim(), ReportPlatformTenant, StringComparison.OrdinalIgnoreCase));
            if (!hasAnyMenu)
            {
                // 平台菜单还没种出来：下一轮启动自然补。
                return 0;
            }

            var nextId = GetNextMenuId(db, "PLAT_MENU");
            var added = 0;

            var group = EnsurePlatMenuRow(db, menus, ref nextId, 0, PlatformReportGroupCode, ReportGroupName,
                null, "fa-solid fa-chart-column", SysMenuEnum.Menu, 25, null,
                "平台报表设计、运行、订阅与导出（顶层分组）", ref added);
            if (group.MstId != 0)
            {
                db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { MstId = 0 })
                    .Where(x => x.Id == group.Id)
                    .ExecuteCommand();
                group.MstId = 0;
            }

            var tabIds = new List<decimal> { group.Id };

            foreach (var menu in PlatformReportMenus)
            {
                var tab = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, menu.Code, menu.Name,
                    menu.Path, menu.Icon, SysMenuEnum.Tab, menu.OrderNo, null,
                    "平台报表设计、运行与导出", ref added);

                if (tab.MstId != group.Id)
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { MstId = group.Id })
                        .Where(x => x.Id == tab.Id)
                        .ExecuteCommand();
                    tab.MstId = group.Id;
                }

                if (!string.Equals(tab.Name, menu.Name, StringComparison.Ordinal))
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { Name = menu.Name })
                        .Where(x => x.Id == tab.Id)
                        .ExecuteCommand();
                    tab.Name = menu.Name;
                }

                tabIds.Add(tab.Id);
            }

            // 分组与页签都要能在「平台角色 → 角色授权」里勾选；按钮按角色口径由 PlatRoleSeeds / 手工授权下发。
            var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
            foreach (var role in roles)
            {
                GrantPlatMenus(db, role.Id, tabIds, role.Code ?? ReportPlatformTenant);
            }

            return added;
        }
    }
}
