using System.ComponentModel;
using System.Reflection;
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
            ("plat_basedata", "基础数据", null, "fa-solid fa-database", SysMenuEnum.Menu, 4),
            ("plat_basedata_config", "系统配置", "/plat/basedata/config", "fa-solid fa-sliders", SysMenuEnum.Tab, 1),
            // 租户配置：品牌 / 安全设置 / 功能开关都是「审核通过时拷给新租户」的输入项，和系统配置一起放最前
            ("plat_basedata_tenant_config", "租户配置", "/plat/basedata/tenant-config", "fa-solid fa-palette", SysMenuEnum.Tab, 2),
            ("plat_basedata_param", "数据字典", "/plat/basedata/param", "fa-solid fa-book", SysMenuEnum.Tab, 3),
            ("plat_basedata_import", "导入配置", "/plat/basedata/import", "fa-solid fa-file-import", SysMenuEnum.Tab, 4),
            ("plat_basedata_menu", "租户菜单", "/plat/basedata/menu", "fa-solid fa-sitemap", SysMenuEnum.Tab, 5),
            ("plat_basedata_role", "租户角色", "/plat/basedata/role", "fa-solid fa-user-shield", SysMenuEnum.Tab, 6),
            // 流水号规则：接口令牌的「生成编码」按规则编码 SYS_API_TOKEN 取号，租户审核通过时整表拷给新租户
            ("plat_basedata_number", "流水号规则", "/plat/basedata/number-rule", "fa-solid fa-hashtag", SysMenuEnum.Tab, 7),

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
            ("plat_ops_job", "定时任务", "/jobs", "fa-solid fa-clock", SysMenuEnum.Tab, 1),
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

            // 定时任务页签指向「定时任务服务」应用（BaseCore.JobHost）的 /jobs：
            // 老库里它是内置 Blazor 页（/plat/ops/job、没挂应用），这里一并纠正。
            if (opsId is not null)
            {
                var jobTab = db.Queryable<PlatMenu>()
                    .IgnoreAllFilters()
                    .Where(x => x.Code == "plat_ops_job" && x.TenantId == "PLATFORM")
                    .First();
                if (jobTab is not null
                    && (!string.Equals(jobTab.AppCode, JobHostAppCode, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(jobTab.Path, "/jobs", StringComparison.OrdinalIgnoreCase)))
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { Path = "/jobs", AppCode = JobHostAppCode })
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

                foreach (var (suffix, code) in new[] { ("list", "import_cfg_list"), ("add", "import_cfg_add"), ("upd", "import_cfg_upd"), ("del", "import_cfg_del"), ("template", "import_cfg_tpl") })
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
                IsVisible = true,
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

        #endregion
    }
}
