using System.ComponentModel;
using System.Reflection;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）—— 菜单 / 页签 / 按钮种子部分（partial）。
    /// </summary>
    /// <remarks>从 <c>DBSeedService.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class DBSeedService
    {
        #region 菜单 / 页签 / 按钮种子

        /// <summary>
        /// 平台侧「基础数据」菜单树（缺就补）：一个菜单 + 9 个页签
        /// </summary>
        /// <remarks>
        /// 这些页签复用租户侧的 Sys* 控制器来读写模板租户的数据，
        /// “以模板租户身份工作”的开关是请求头 X-Act-Tenant（见 HttpContextHelper.ActTenantId）。
        /// 「租户角色」页维护的是模板租户的角色：租户审核通过时按这些角色连同授权一起拷给新租户。
        /// </remarks>
        private static readonly (string Code, string Name, string? Path, string Icon, SysMenuEnum Type, decimal OrderNo)[] BaseDataMenus =
        {
            // 顶层排序 90 = 排在最后：基础数据是「出厂模板维护」，日常用得少，压在导航最下面是产品口径
            // （顶层顺序统一由 EnsurePlatformTopMenuOrder 校正，改这里即可迁移老库）
            ("plat_basedata", "基础数据", null, "fa-solid fa-database", SysMenuEnum.Menu, 90),
            ("plat_basedata_config", "系统配置", "/plat/basedata/config", "fa-solid fa-sliders", SysMenuEnum.Tab, 1),
            // 租户配置：品牌 / 安全设置 / 功能开关都是「审核通过时拷给新租户」的输入项，和系统配置一起放最前
            ("plat_basedata_tenant_config", "租户配置", "/plat/basedata/tenant-config", "fa-solid fa-palette", SysMenuEnum.Tab, 2),
            ("plat_basedata_param", "数据字典", "/plat/basedata/param", "fa-solid fa-book", SysMenuEnum.Tab, 3),
            ("plat_basedata_import", "导入配置", "/plat/basedata/import", "fa-solid fa-file-import", SysMenuEnum.Tab, 4),
            ("plat_basedata_menu", "租户菜单", "/plat/basedata/menu", "fa-solid fa-sitemap", SysMenuEnum.Tab, 5),
            ("plat_basedata_role", "租户角色", "/plat/basedata/role", "fa-solid fa-user-shield", SysMenuEnum.Tab, 6),
            // 流水号规则：接口令牌的「生成编码」按规则编码 SYS_API_TOKEN 取号，租户审核通过时整表拷给新租户
            ("plat_basedata_number", "流水号规则", "/plat/basedata/number-rule", "fa-solid fa-hashtag", SysMenuEnum.Tab, 7),
            // 应用配置：菜单「所属应用」下拉用的前端服务清单（local / jobhost / printhost），审核通过时随流水号规则一起拷给新租户
            ("plat_basedata_app", "应用配置", "/plat/basedata/app", "fa-solid fa-cubes", SysMenuEnum.Tab, 8),

            // 注：「数据库连接」页签已挪到「运维管理」分组（见 PlatformOpsMenus / EnsurePlatformOpsMenus），
            // 不能再留在本表里——本表会校正 OrderNo，会把已挪走的页签顺序又按 8 写回去。

            // 组织管理：与租户侧的 /admin/sys/org 是同一张 SysOrg 表，这里只是把身份切到模板租户 BASEDATA
            ("plat_bd_org", "组织管理", "/plat/basedata/org", "fa-solid fa-network-wired", SysMenuEnum.Tab, 9)
        };

        /// <summary>
        /// 平台「运维管理」页签（挂在同一分组下，由 EnsurePlatformOpsMenus 建分组后补齐）
        /// </summary>
        /// <remarks>
        /// 定时任务 / 任务执行日志 / 在线用户是运维视角的页面，和「基础数据」（出厂模板维护）语义不同，
        /// 所以单独一个分组；数据库连接也从基础数据挪进来（同上表，只是入口换了位置）。
        /// </remarks>
        private static readonly (string Code, string Name, string? Path, string Icon, SysMenuEnum Type, decimal OrderNo)[] PlatformOpsMenus =
        {
            ("plat_ops", "运维管理", null, "fa-solid fa-screwdriver-wrench", SysMenuEnum.Menu, 5),
            ("plat_ops_job", "定时任务", "/plat/ops/job", "fa-solid fa-clock", SysMenuEnum.Tab, 1),
            ("plat_ops_job_log", "任务执行日志", "/plat/ops/job-log", "fa-solid fa-list-check", SysMenuEnum.Tab, 2),
            ("plat_ops_online", "在线用户", "/plat/online", "fa-solid fa-signal", SysMenuEnum.Tab, 3)
        };

        /// <summary>
        /// 补齐平台「运维管理」菜单（幂等）：建分组 → 补页签 → 把数据库连接从基础数据挪过来 → 清掉已下线的定时任务令牌页签
        /// </summary>
        public static int EnsurePlatformOpsMenus(ISqlSugarClient db)
        {
            var added = 0;
            decimal? opsId = null;

            foreach (var seed in PlatformOpsMenus)
            {
                var existing = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == seed.Code && x.TenantId == "PLATFORM")
                    .First();

                if (existing is null)
                {
                    if (seed.Code == "plat_ops")
                    {
                        opsId = null;
                    }
                    else if (opsId is null)
                    {
                        opsId = db.Queryable<PlatMenu>()
                            .IgnoreAllFilters()
                            .Where(x => x.Code == "plat_ops" && x.TenantId == "PLATFORM")
                            .Select(x => (decimal?)x.Id)
                            .First();
                    }

                    if (seed.Code != "plat_ops" && opsId is null)
                    {
                        LogSaveHelper.LogSaveError($"补齐平台运维菜单失败：找不到分组 plat_ops（{seed.Code}）", "DBSeedService");
                        continue;
                    }

                    var row = new PlatMenu
                    {
                        Id = GetNextMenuId(db, "PLAT_MENU"),
                        MstId = seed.Code == "plat_ops" ? 0 : opsId!.Value,
                        Code = seed.Code,
                        Name = seed.Name,
                        Icon = seed.Icon,
                        Type = seed.Type,
                        Path = seed.Path,
                        OrderNo = seed.OrderNo,
                        IsEnabled = true,
                        IsDeleted = false,
                        TenantId = "PLATFORM",
                        CreatedId = 1
                    };
                    db.Insertable(row).ExecuteCommand();
                    added++;
                }
                else
                {
                    if (existing.IsDeleted || !existing.IsEnabled)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { IsDeleted = false, IsEnabled = true })
                            .Where(x => x.Id == existing.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    if (seed.Code == "plat_ops")
                    {
                        opsId = existing.Id;
                    }
                    else if (opsId is not null && existing.MstId != opsId.Value)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { MstId = opsId.Value, OrderNo = seed.OrderNo })
                            .Where(x => x.Id == existing.Id)
                            .ExecuteCommand();
                        added++;
                    }
                }
            }

            // 数据库连接：从「基础数据」挪到「运维管理」下（页面路由不动）
            if (opsId is not null)
            {
                var dbConn = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == "plat_basedata_db" && x.TenantId == "PLATFORM")
                    .First();
                if (dbConn is not null && !dbConn.IsDeleted && dbConn.MstId != opsId.Value)
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { MstId = opsId.Value, OrderNo = 4 })
                        .Where(x => x.Id == dbConn.Id)
                        .ExecuteCommand();
                    added++;
                }
            }

            // 平台定时任务页签改回后台内置网格（/plat/ops/job、AppCode 清空）：
            // 用户要求在底座里能追溯新建人/修改人，任务列表不再打开外部调度服务界面。
            if (opsId is not null)
            {
                var jobTab = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == "plat_ops_job" && x.TenantId == "PLATFORM")
                    .First();
                if (jobTab is not null
                    && (!string.IsNullOrEmpty(jobTab.AppCode)
                        || !string.Equals(jobTab.Path, "/plat/ops/job", StringComparison.OrdinalIgnoreCase)))
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { Path = "/plat/ops/job", AppCode = null })
                        .Where(x => x.Id == jobTab.Id)
                        .ExecuteCommand();
                    added++;
                }
            }

            // 已下线：定时任务令牌页（改由租户「接口令牌」页签发带 job:* 范围的令牌），硬删菜单行与平台角色授权
            var retired = db.Queryable<PlatMenu>()
                .IgnoreAllFilters()
                .Where(x => x.Code == "plat_basedata_job_token")
                .ToList();
            if (retired.Count > 0)
            {
                var retiredIds = retired.Select(x => x.Id).ToList();
                var childIds = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => retiredIds.Contains(x.MstId))
                    .Select(x => x.Id)
                    .ToList();
                retiredIds.AddRange(childIds);

                db.Deleteable<PlatRolePermission>()
                    .Where(x => retiredIds.Contains(x.MenuId))
                    .ExecuteCommand();
                db.Deleteable<PlatMenu>()
                    .Where(x => retiredIds.Contains(x.Id))
                    .ExecuteCommand();
                added += retired.Count;
            }

            // 已下线：平台侧历史上多出来的两颗「在线用户」页签。
            // 平台侧只保留「运维管理 → 在线用户」（plat_ops_online，/plat/online）这一颗——
            // 「平台管理 → 在线用户」（plat_online）指向的是同一个页面，并排出现就是两个同名入口。
            // 保留那颗的按钮节点（查询 / 强制下线）与角色授权，从旧页签上接过来，权限码不变；
            // 旧页签本身硬删（软删会继续占着侧边栏排序位）。
            if (opsId is not null)
            {
                var keepOnlineId = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == "plat_ops_online" && x.TenantId == "PLATFORM")
                    .Select(x => (decimal?)x.Id)
                    .First();

                if (keepOnlineId is not null)
                {
                    var legacyOnline = db.Queryable<PlatMenu>()
                        .IgnoreAllFilters()
                        .Where(x => x.Code == "plat_online" && x.TenantId == "PLATFORM")
                        .First();

                    if (legacyOnline is not null)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { MstId = keepOnlineId.Value })
                            .Where(x => x.MstId == legacyOnline.Id)
                            .ExecuteCommand();

                        db.Updateable<PlatRolePermission>()
                            .SetColumns(x => new PlatRolePermission { MenuId = keepOnlineId.Value })
                            .Where(x => x.MenuId == legacyOnline.Id)
                            .ExecuteCommand();

                        db.Deleteable<PlatMenu>()
                            .Where(x => x.Id == legacyOnline.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    // 「基础数据 → 在线用户」（plat_basedata_online）也是历史入口：它打开的是模板租户
                    // BASEDATA 的在线会话（页面 /admin/plat/basedata/online 仍在，直接输地址可用），
                    // 和「运维管理 → 在线用户」放在一起同样是两个同名页签，一并下线（整棵删：页签 + 查询/强制下线按钮 + 授权）。
                    var legacyBaseDataOnline = db.Queryable<PlatMenu>()
                        .IgnoreAllFilters()
                        .Where(x => x.Code == "plat_basedata_online" && x.TenantId == "PLATFORM")
                        .First();

                    if (legacyBaseDataOnline is not null)
                    {
                        var retireIds = new List<decimal> { legacyBaseDataOnline.Id };
                        retireIds.AddRange(db.Queryable<PlatMenu>()
                            .IgnoreAllFilters()
                            .Where(x => x.MstId == legacyBaseDataOnline.Id)
                            .Select(x => x.Id)
                            .ToList());

                        db.Deleteable<PlatRolePermission>()
                            .Where(x => retireIds.Contains(x.MenuId))
                            .ExecuteCommand();

                        db.Deleteable<PlatMenu>()
                            .Where(x => retireIds.Contains(x.Id))
                            .ExecuteCommand();
                        added++;
                    }
                }
            }

            // 已下线：平台管理下的「数据库连接」页签（plat_db_connection，/plat/db-connection）。
            // 平台侧只保留「运维管理 → 数据库连接」（plat_basedata_db，/plat/basedata/db-connection）这一颗：
            // 同一个页签在「平台管理」和「运维管理」下各挂一份，用户看到的就是两个同名入口。
            // 保留那颗的按钮节点（查询/新增/修改/删除/测试连接）与角色授权从旧页签接过来，
            // 权限码统一成控制器口径 sys_db_connection:*（历史上是 plat_dbconn_*，已由幂等迁移改名）；
            // 旧页签本身硬删（软删会继续占着侧边栏排序位）。页面 /admin/plat/db-connection 仍在，直接输地址可用。
            if (opsId is not null)
            {
                var keepDbConnId = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == "plat_basedata_db" && x.TenantId == "PLATFORM")
                    .Select(x => (decimal?)x.Id)
                    .First();

                if (keepDbConnId is not null)
                {
                    var legacyDbConn = db.Queryable<PlatMenu>()
                        .IgnoreAllFilters()
                        .Where(x => x.Code == "plat_db_connection" && x.TenantId == "PLATFORM")
                        .ToList();

                    foreach (var legacy in legacyDbConn)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { MstId = keepDbConnId.Value })
                            .Where(x => x.MstId == legacy.Id)
                            .ExecuteCommand();

                        db.Updateable<PlatRolePermission>()
                            .SetColumns(x => new PlatRolePermission { MenuId = keepDbConnId.Value })
                            .Where(x => x.MenuId == legacy.Id)
                            .ExecuteCommand();

                        db.Deleteable<PlatMenu>()
                            .Where(x => x.Id == legacy.Id)
                            .ExecuteCommand();
                        added++;
                    }
                }
            }

            return added;
        }

        /// <summary>
        /// 补齐平台「基础数据」菜单（幂等，按 Code 判重）
        /// </summary>
        public static void EnsureBaseDataMenus(ISqlSugarClient db)
        {
            var added = 0;
            decimal? menuId = null;

            foreach (var seed in BaseDataMenus)
            {
                var existing = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == seed.Code)
                    .First();

                if (existing is not null)
                {
                    if (seed.Type == SysMenuEnum.Menu)
                    {
                        menuId = existing.Id;
                    }

                    if (existing.IsDeleted)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { IsDeleted = false, IsEnabled = true })
                            .Where(x => x.Id == existing.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    // 早期版本把 Path 写成了带 /admin 前缀的绝对地址，侧边栏会拼成 /admin/admin/...，
                    // 被区域守卫判成“走错区域”。这里是自愈：只校正基址不同、指向同一个页面的路径。
                    if (!string.IsNullOrWhiteSpace(seed.Path)
                        && !string.Equals(existing.Path, seed.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { Path = seed.Path })
                            .Where(x => x.Id == existing.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    // 页签顺序也按本表校正：新页签只能插在末尾，不校正的话老库里的顺序会跟菜单对不上
                    if (seed.OrderNo != 0 && existing.OrderNo != seed.OrderNo)
                    {
                        db.Updateable<PlatMenu>()
                            .SetColumns(x => new PlatMenu { OrderNo = seed.OrderNo })
                            .Where(x => x.Id == existing.Id)
                            .ExecuteCommand();
                    }

                    continue;
                }

                if (seed.Type == SysMenuEnum.Tab && menuId is null)
                {
                    LogSaveHelper.LogSaveError($"补齐基础数据菜单跳过：父菜单 {BaseDataMenus[0].Code} 还没有建出来", "DBSeed");
                    return;
                }

                var id = GetNextMenuId(db, "PLAT_MENU");
                db.Insertable(new PlatMenu
                {
                    Id = id,
                    MstId = seed.Type == SysMenuEnum.Menu ? 0 : menuId!.Value,
                    Code = seed.Code,
                    Name = seed.Name,
                    Path = seed.Path,
                    Icon = seed.Icon,
                    Type = seed.Type,
                    IsVisible = true,
                    OrderNo = seed.OrderNo,
                    TenantId = "PLATFORM",
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                }).ExecuteCommand();

                if (seed.Type == SysMenuEnum.Menu)
                {
                    menuId = id;
                }

                added++;
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台基础数据菜单 +{added} 条", "DBSeed");
            }
        }

        /// <summary>
        /// 补齐系统管理下的「导入配置」页签（页面早就有了，菜单一直没种，见 Sys/ImportConfig.razor）。
        /// </summary>
        /// <remarks>
        /// 必须排在 <c>TenantInitService.EnsureTenantAdminMenus</c> 之前：那个方法按现有菜单给
        /// 存量租户的超管角色补授权，菜单行晚于它建出来就进不了左导航（要等下一次重启）。
        /// </remarks>
        public static void EnsureImportConfigMenu(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_MENU", false))
            {
                return;
            }

            var menus = db.Queryable<SysMenu>().IgnoreAllFilters().ToList();

            // 作用域 = 现有菜单里出现过的租户 + 租户表里的租户；
            // 没有菜单副本的租户不凭空造一套，免得出现「空租户的左导航里冒出一堆页签」。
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
                foreach (var code in db.Queryable<SysTenant>().IgnoreAllFilters().Where(x => !x.IsDeleted).Select(x => x.Code).ToList())
                {
                    if (!string.IsNullOrWhiteSpace(code))
                    {
                        scopes.Add(code!.Trim());
                    }
                }
            }

            if (scopes.Count == 0)
            {
                return;
            }

            var nextId = GetNextMenuId(db, "sys_menu");
            var added = 0;

            foreach (var tenantId in scopes)
            {
                var sysGroup = menus.FirstOrDefault(x => !x.IsDeleted
                                                          && string.Equals(x.Code, "sys", StringComparison.OrdinalIgnoreCase)
                                                          && string.Equals((x.TenantId ?? string.Empty).Trim(), tenantId, StringComparison.OrdinalIgnoreCase));
                if (sysGroup is null)
                {
                    continue;
                }

                var importTab = EnsureMenuRow(db, menus, ref nextId, tenantId, sysGroup.Id, "sys_import_config",
                    "导入配置", "/sys/import-config", "fa-solid fa-file-import", SysMenuEnum.Tab, 9, null, null, ref added);

                // 按钮编号 = 权限码把冒号换成下划线（编号列已加宽到 50），不再手写 import_cfg_* 这类短编号。
                foreach (var (suffix, code) in new[]
                         {
                             ("list", "sys_import_config_list"), ("add", "sys_import_config_add"),
                             ("upd", "sys_import_config_upd"), ("del", "sys_import_config_del"),
                             ("template", "sys_import_config_template")
                         })
                {
                    EnsureMenuRow(db, menus, ref nextId, tenantId, importTab.Id, code,
                        suffix switch
                        {
                            "list" => "查询",
                            "add" => "新增",
                            "upd" => "修改",
                            "del" => "删除",
                            _ => "下载模板"
                        }, null, null, SysMenuEnum.Button, 0, $"sys_import_config:{suffix}", "导入配置", ref added);
                }
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐「导入配置」菜单 +{added} 条", "DBSeed");
            }
        }

        /// <summary>
        /// 按 <c>Code + TenantId</c> 找菜单行：缺就插、软删的复活、页签路径与权限码就地校正。
        /// </summary>
        private static SysMenu EnsureMenuRow(
            ISqlSugarClient db, List<SysMenu> menus, ref decimal nextId, string tenantId, decimal mstId,
            string code, string name, string? path, string? icon, SysMenuEnum type, decimal orderNo,
            string? permissionCode, string? description, ref int added)
        {
            var existed = menus.FirstOrDefault(x =>
                string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.TenantId ?? string.Empty).Trim(), tenantId, StringComparison.OrdinalIgnoreCase));

            if (existed is not null)
            {
                if (existed.IsDeleted)
                {
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu { IsDeleted = false, IsEnabled = true })
                        .Where(x => x.Id == existed.Id)
                        .ExecuteCommand();
                    existed.IsDeleted = false;
                    existed.IsEnabled = true;
                    added++;
                }

                // 老副本里可能把 Path 写成带 /admin 的绝对地址，侧边栏再补一次前缀就变成 /admin/admin/...
                if (type == SysMenuEnum.Tab && !string.IsNullOrWhiteSpace(path)
                    && !string.Equals(existed.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu { Path = path })
                        .Where(x => x.Id == existed.Id)
                        .ExecuteCommand();
                    existed.Path = path;
                }

                if (!string.IsNullOrWhiteSpace(permissionCode)
                    && !string.Equals(existed.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase))
                {
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu { PermissionCode = permissionCode })
                        .Where(x => x.Id == existed.Id)
                        .ExecuteCommand();
                    existed.PermissionCode = permissionCode;
                }

                return existed;
            }

            var row = new SysMenu
            {
                Id = nextId++,
                MstId = mstId,
                Code = code,
                Name = name,
                Path = path,
                Icon = icon,
                Type = type,
                PermissionCode = permissionCode,
                Description = description ?? string.Empty,
                // 敏感按钮出厂不画界面入口，权限码照常可授权（见 MenuButtonDefaults）。
                IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode),
                IsEnabled = true,
                IsCustom = false,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = tenantId,
                OrgId = 0
            };

            db.Insertable(row).ExecuteCommand();
            menus.Add(row);
            added++;
            return row;
        }

        /// <summary>取下一批菜单主键（真实库主键为数字串，直接 max+1）</summary>
        private static decimal GetNextMenuId(ISqlSugarClient db, string table)
            => db.Ado.SqlQuerySingle<decimal>($"select coalesce(max(id), 0) from {table}") + 1;

        /// <summary>
        /// 补齐平台「运维管理 → 文件管理」页签（幂等）
        /// </summary>
        /// <remarks>
        /// <para>
        /// 新库由 <c>DBInit.InitPlatMenu</c> 直接种出（Id 1035 + 10351~10353），老库升级上来时没有这个入口，
        /// 所以这里按 Code 幂等补：缺就插、软删的复活、路径/权限码就地校正。
        /// </para>
        /// <para>
        /// 页签与租户侧 <c>/admin/file</c> 是同一套后端（File 控制器 + SYS_FILE 元数据），
        /// 平台的权限码也统一用控制器口径 <c>file:*</c>（历史上是 <c>plat_file:*</c> 别名，已由幂等迁移改名）。
        /// 挂「运维管理」而不是「平台管理」：文件是运行期产物，和定时任务 / 执行日志一类。
        /// </para>
        /// </remarks>
        public static int EnsurePlatformFileMenu(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
            var nextId = GetNextMenuId(db, "PLAT_MENU");
            var added = 0;

            var opsGroup = menus.FirstOrDefault(x =>
                string.Equals(x.Code, "plat_ops", StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.TenantId ?? string.Empty).Trim(), "PLATFORM", StringComparison.OrdinalIgnoreCase)
                && !x.IsDeleted);

            if (opsGroup is null)
            {
                // 分组还没建出来时不要硬插到顶层：EnsurePlatformOpsMenus 先跑，下一轮启动自然会补。
                return 0;
            }

            var tab = EnsurePlatMenuRow(db, menus, ref nextId, opsGroup.Id, "plat_ops_file", "文件管理",
                "/plat/file", "fa-regular fa-folder-open", SysMenuEnum.Tab, 5,
                "file:list", "全平台文件（SYS_FILE 元数据）", ref added);

            var buttons = new List<PlatMenu>
            {
                EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "file_list", "查询",
                    null, null, SysMenuEnum.Button, 1, "file:list", null, ref added),
                EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "file_upload", "上传",
                    null, null, SysMenuEnum.Button, 2, "file:upload", null, ref added),
                EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "file_del", "删除",
                    null, null, SysMenuEnum.Button, 3, "file:del", null, ref added)
            };

            // 页签要能在「平台角色 → 角色授权」里被勾选到，所以给所有平台角色补一行页签；
            // 按钮（查询 / 上传 / 删除）按角色口径由 PlatRoleSeeds 下发，不再一把梭全授给所有角色。
            // 超管不看授权行（IsSuperAdmin 直通），其余角色按各自的权限码校验兜底。
            var fileMenuIds = new List<decimal> { tab.Id };
            var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
            foreach (var role in roles)
            {
                GrantPlatMenus(db, role.Id, fileMenuIds, role.Code ?? "PLATFORM");
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台「文件管理」菜单 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>
        /// 补齐平台「运维管理 → 打印模板」页签 + 4 个按钮权限码（幂等）
        /// </summary>
        /// <remarks>
        /// <para>
        /// 新库由 <c>DBInit.InitPlatMenu</c> 直接种出（Id 1036 + 10361~10364），老库升级上来时没有这个入口，
        /// 所以这里按 Code 幂等补：缺就插、软删的复活、路径/权限码就地校正。
        /// </para>
        /// <para>
        /// 页签与租户侧 <c>/admin/sys/print</c> 是同一套后端（SysPrintTemplate 控制器 + SYS_PRINT_TEMPLATE 元数据），
        /// 平台权限码同样用控制器口径 <c>sys_print_template:*</c>，不新造 <c>plat_print_template</c> 别名。
        /// 挂「运维管理」而不是「平台管理」：模板是运行期配置，和定时任务 / 执行日志 / 文件一类。
        /// </para>
        /// <para>
        /// 页签授权给所有平台角色（能在左导航看到入口），按钮留给「平台角色 → 角色授权」按需勾选，
        /// 非超管角色的默认口径在 <see cref="DBInit.InitPlatRole"/> / 本类的 <c>PlatRoleSeeds</c> 里。
        /// </para>
        /// </remarks>
        public static int EnsurePlatformPrintTemplateMenu(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
            var nextId = GetNextMenuId(db, "PLAT_MENU");
            var added = 0;

            var opsGroup = menus.FirstOrDefault(x =>
                string.Equals(x.Code, "plat_ops", StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.TenantId ?? string.Empty).Trim(), "PLATFORM", StringComparison.OrdinalIgnoreCase)
                && !x.IsDeleted);

            if (opsGroup is null)
            {
                // 分组还没建出来时不要硬插到顶层：EnsurePlatformOpsMenus 先跑，下一轮启动自然会补。
                return 0;
            }

            var tab = EnsurePlatMenuRow(db, menus, ref nextId, opsGroup.Id, "plat_ops_print", "打印模板",
                "/plat/ops/print", "fa-solid fa-file-lines", SysMenuEnum.Tab, 6,
                "sys_print_template:list", "全平台打印模板（SYS_PRINT_TEMPLATE 元数据）", ref added);

            // 按钮编号 = 权限码把冒号换成下划线（21 字符，PLAT_MENU.Code 是 varchar(50)）
            _ = EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_print_template_list", "查询",
                null, null, SysMenuEnum.Button, 1, "sys_print_template:list", null, ref added);
            _ = EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_print_template_add", "新增",
                null, null, SysMenuEnum.Button, 2, "sys_print_template:add", null, ref added);
            _ = EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_print_template_upd", "修改",
                null, null, SysMenuEnum.Button, 3, "sys_print_template:upd", null, ref added);
            _ = EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_print_template_del", "删除",
                null, null, SysMenuEnum.Button, 4, "sys_print_template:del", null, ref added);

            // 页签要能在「平台角色 → 角色授权」里被勾选到，所以给所有平台角色补一行页签；
            // 按钮按角色口径由 PlatRoleSeeds 下发，不再一把梭全授给所有角色。
            var tabIds = new List<decimal> { tab.Id };
            var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
            foreach (var role in roles)
            {
                GrantPlatMenus(db, role.Id, tabIds, role.Code ?? "PLATFORM");
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台「打印模板」菜单 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>
        /// 补齐平台「应用更新」页签 + 6 个按钮权限码（幂等）
        /// </summary>
        /// <remarks>
        /// <para>
        /// App 更新包管理与版本检查：页签路径 <c>/admin/plat/apprelease</c>（种子里的 Path 不带 /admin，
        /// 由侧边栏拼前缀），挂在「平台管理」（Code = plat_sys）下。
        /// </para>
        /// <para>
        /// 权限码按控制器名推导口径（SysAppRelease ⇒ <c>sys_app_release:*</c>）：
        /// List/Dels/Save 走约定动词；Load / UploadPackage / Publish 不是约定动词，
        /// 已在 <c>DomainStartup.RegisterPermissionCodes</c> 显式登记，因此按钮必须把这六个码都承载出来，
        /// 否则自检的「接口权限码都有菜单按钮承载」不过。
        /// 页签授权给所有平台角色，按钮留给「平台角色 → 角色授权」按需勾选（超管直通）。
        /// </para>
        /// </remarks>
        public static int EnsurePlatformAppReleaseMenu(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
            var nextId = GetNextMenuId(db, "PLAT_MENU");
            var added = 0;

            var platGroup = menus.FirstOrDefault(x =>
                string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.TenantId ?? string.Empty).Trim(), "PLATFORM", StringComparison.OrdinalIgnoreCase)
                && !x.IsDeleted);

            if (platGroup is null)
            {
                // 一级分组还没建出来（空库首启的先后顺序）：下一轮启动再补，别硬挂到顶层。
                return 0;
            }

            var tab = EnsurePlatMenuRow(db, menus, ref nextId, platGroup.Id, "plat_app_release", "应用更新",
                "/plat/apprelease", "fa-solid fa-mobile-screen-button", SysMenuEnum.Tab, 8,
                "sys_app_release:list", "App 更新包管理与版本检查（安卓 / iOS / Web）", ref added);

            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_list", "查询", null, null, SysMenuEnum.Button, 1, "sys_app_release:list", null, ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_add", "新增", null, null, SysMenuEnum.Button, 2, "sys_app_release:add", null, ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_upd", "修改", null, null, SysMenuEnum.Button, 3, "sys_app_release:upd", null, ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_del", "删除", null, null, SysMenuEnum.Button, 4, "sys_app_release:del", null, ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_upload", "上传", null, null, SysMenuEnum.Button, 5, "sys_app_release:upload", null, ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tab.Id, "sys_app_release_publish", "发布", null, null, SysMenuEnum.Button, 6, "sys_app_release:publish", null, ref added);

            // 页签要能在「平台角色 → 角色授权」里被勾选到，所以给所有平台角色补一行页签。
            var menuIds = new List<decimal> { tab.Id };
            var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
            foreach (var role in roles)
            {
                GrantPlatMenus(db, role.Id, menuIds, role.Code ?? "PLATFORM");
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台「应用更新」菜单 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>
        /// 补齐平台「公共数据」一级菜单 + 4 个页签 + 每个页签的按钮权限码（幂等）
        /// </summary>
        /// <remarks>
        /// <para>
        /// 「公共数据」放的是跨行业的基础主数据（物料 / 分类 / 物料属性 / 行业包），
        /// 数据行是全局行（TenantId 空串）：平台维护一份，所有租户按表直接读，不按租户复制。
        /// </para>
        /// <para>
        /// 菜单行统一落 PLATFORM 租户（平台菜单的公约定）；按钮权限码按控制器名推导口径
        /// （PlatMaterial ⇒ plat_material:list 等），与 JwtHandler 的权限码规则一致。
        /// 页签授权给所有平台角色，按钮留给「平台角色 → 角色授权」按需勾选（超管直通）。
        /// </para>
        /// </remarks>
        public static int EnsurePublicDataMenus(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
            var nextId = GetNextMenuId(db, "PLAT_MENU");
            var added = 0;

            // 一级分组：插在「基础数据」之后（orderNo 6）
            var group = EnsurePlatMenuRow(db, menus, ref nextId, 0, "plat_publicdata", "公共数据",
                null, "fa-solid fa-boxes-stacked", SysMenuEnum.Menu, 6,
                null, "跨行业公共物料主数据：平台维护一份，所有租户共享", ref added);

            var tabMaterial = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_pd_material", "物料信息",
                "/plat/public-data/material", "fa-solid fa-cube", SysMenuEnum.Tab, 1,
                "plat_material:list", "跨行业公共物料主数据", ref added);

            var tabCategory = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_pd_category", "物料分类",
                "/plat/public-data/category", "fa-solid fa-folder-tree", SysMenuEnum.Tab, 2,
                "plat_material_category:list", "物料分类树（按行业归集）", ref added);

            var tabAttr = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_pd_attr", "物料属性",
                "/plat/public-data/attr", "fa-solid fa-sliders", SysMenuEnum.Tab, 3,
                "plat_material_attr:list", "物料扩展字段的定义（行业差异字段）", ref added);

            var tabIndustry = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_pd_industry", "行业包",
                "/plat/public-data/industry", "fa-solid fa-industry", SysMenuEnum.Tab, 4,
                "plat_material_industry:list", "行业包：一行一个行业", ref added);

            // 按钮权限码：控制器 + 动作，与 JwtHandler.BuildPermissionCode 的推导口径保持一致
            EnsurePublicDataButtons(db, menus, ref nextId, tabMaterial.Id, "plat_material", 1, ref added);

            // 物料属性取值（EAV）的入口是「物料信息」行内的「属性」按钮，但接口属于另一个控制器
            // （PlatMaterialAttrValue ⇒ plat_material_attr_value:load|save），按「主子表子控制器也要补菜单按钮」
            // 的约定挂在物料信息页签下：否则非超管既勾不到这两个码，页面上也看不见入口。
            EnsurePlatMenuRow(db, menus, ref nextId, tabMaterial.Id, "plat_material_attr_value_load", "属性取值·查看",
                null, null, SysMenuEnum.Button, 5, "plat_material_attr_value:load",
                "物料扩展属性（EAV）取值的读取", ref added);
            EnsurePlatMenuRow(db, menus, ref nextId, tabMaterial.Id, "plat_material_attr_value_save", "属性取值·保存",
                null, null, SysMenuEnum.Button, 6, "plat_material_attr_value:save",
                "物料扩展属性（EAV）取值的保存", ref added);

            EnsurePublicDataButtons(db, menus, ref nextId, tabCategory.Id, "plat_material_category", 1, ref added);
            EnsurePublicDataButtons(db, menus, ref nextId, tabAttr.Id, "plat_material_attr", 1, ref added);
            EnsurePublicDataButtons(db, menus, ref nextId, tabIndustry.Id, "plat_material_industry", 1, ref added);

            // 页签（不含按钮）授权给所有平台角色，否则菜单勾不出来；按钮按角色再配
            var tabIds = new List<decimal> { tabMaterial.Id, tabCategory.Id, tabAttr.Id, tabIndustry.Id };
            var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
            foreach (var role in roles)
            {
                GrantPlatMenus(db, role.Id, tabIds, role.Code ?? "PLATFORM");
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台「公共数据」菜单 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>
        /// 给某个页签补齐 list/add/upd/del 四个按钮（缺就插，已存在则校正权限码）
        /// </summary>
        /// <param name="db">库连接</param>
        /// <param name="menus">已加载的平台菜单</param>
        /// <param name="nextId">下一个主键</param>
        /// <param name="parentId">所属页签主键</param>
        /// <param name="permissionPrefix">权限码前缀（控制器蛇形名）</param>
        /// <param name="startOrder">起始排序号</param>
        /// <param name="added">计数器</param>
        private static void EnsurePublicDataButtons(
            ISqlSugarClient db, List<PlatMenu> menus, ref decimal nextId, decimal parentId,
            string permissionPrefix, int startOrder, ref int added)
        {
            var specs = new (string Code, string Name, string Action)[]
            {
                (permissionPrefix + "_list", "查询", "list"),
                (permissionPrefix + "_add", "新增", "add"),
                (permissionPrefix + "_upd", "修改", "upd"),
                (permissionPrefix + "_del", "删除", "del")
            };

            var order = startOrder;
            foreach (var spec in specs)
            {
                EnsurePlatMenuRow(db, menus, ref nextId, parentId, spec.Code, spec.Name,
                    null, null, SysMenuEnum.Button, order++, $"{permissionPrefix}:{spec.Action}", null, ref added);
            }
        }

        /// <summary>
        /// 校正平台顶层导航的顺序（每次启动幂等执行）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 顺序口径：首页 0、租户管理 1、平台管理 2、消息中心 3（与平台管理同级、紧随其后）、日志管理 4、
        /// 运维管理 5、公共数据 6、报表管理 25，基础数据 90 压在导航最末。
        /// </para>
        /// <para>
        /// 为什么不只改建菜单的种子：<c>EnsurePlatMenuRow</c> 只在「新建行时」用传入的 OrderNo，
        /// 已存在的行不会校正（免得用户手工调过的顺序被启动改回去）；而老库里 plat_log 是 3、plat_basedata 是 4，
        /// 只改种子迁移不到存量库。顶层顺序属于产品口径、不是用户数据，所以单独在这里统一校正；
        /// 只动「编码命中且已在顶层」的行，二级页签的排序不归这里管。
        /// </para>
        /// </remarks>
        public static int EnsurePlatformTopMenuOrder(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var orders = new (string Code, decimal OrderNo)[]
            {
                ("plat_home", 0),
                ("plat_tenant", 1),
                ("plat_sys", 2),
                ("plat_msg", 3),
                ("plat_log", 4),
                ("plat_ops", 5),
                ("plat_publicdata", 6),
                ("plat_report_center", 25),
                ("plat_basedata", 90)
            };

            var changed = 0;

            foreach (var (code, orderNo) in orders)
            {
                // 消息中心在老库里还挂在「平台管理」下：先挪回顶层，再校正顺序
                changed += db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { MstId = 0 })
                    .Where(x => x.TenantId == MessagePlatformTenant && x.Code == code
                                && x.MstId != 0 && !x.IsDeleted)
                    .ExecuteCommand();

                changed += db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { OrderNo = orderNo })
                    .Where(x => x.TenantId == MessagePlatformTenant && x.Code == code
                                && x.MstId == 0 && x.OrderNo != orderNo && !x.IsDeleted)
                    .ExecuteCommand();
            }

            if (changed > 0)
            {
                LogSaveHelper.LogSysData($"校正平台顶层菜单顺序 {changed} 行", "DBSeed");
            }

            return changed;
        }

        /// <summary>
        /// 补齐平台页签图标（幂等）：只给「图标为空」的行补 FontAwesome 图标，不覆盖用户改过的图标。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 2026-11-23：平台管理下的 6 个页签（管理员管理 / 平台角色 / 平台菜单 / 平台配置 / 租户列表 / 租户审核）
        /// 建种子时 <c>InitPlatMenu</c> 就没写 <c>Icon</c>，不是迁移丢的 —— 导航里只剩文字。
        /// 新库靠种子（已补）即可；老库的行只在首次初始化时插过一次，所以这里每次启动按编码补一次。
        /// </para>
        /// <para>
        /// 与 <see cref="EnsurePlatformTopMenuOrder"/> 同一口径：图标属于出厂观感、不是用户数据，
        /// 但为了不把用户在「平台菜单」页改过的图标刷掉，只填空值（null / 空串）。
        /// </para>
        /// </remarks>
        public static int EnsurePlatformMenuIcons(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                return 0;
            }

            var icons = new (string Code, string Icon)[]
            {
                ("plat_admin", "fa-solid fa-user"),
                ("plat_role", "fa-solid fa-users"),
                ("plat_menu", "fa-solid fa-sitemap"),
                ("plat_config", "fa-solid fa-sliders"),
                ("plat_tenant_list", "fa-solid fa-list"),
                ("plat_tenant_audit", "fa-solid fa-user-check")
            };

            var changed = 0;
            foreach (var (code, icon) in icons)
            {
                changed += db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { Icon = icon })
                    .Where(x => x.TenantId == MessagePlatformTenant && x.Code == code
                                && !x.IsDeleted && (x.Icon == null || x.Icon == ""))
                    .ExecuteCommand();
            }

            if (changed > 0)
            {
                LogSaveHelper.LogSysData($"补齐平台页签图标 {changed} 行", "DBSeed");
            }

            return changed;
        }

        #endregion
    }
}
