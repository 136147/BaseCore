using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 租户初始化（partial）—— 种子数据部分：模板租户、菜单、字典、配置、角色的跨租户复制与补齐。
    /// </summary>
    /// <remarks>从 <c>TenantInitService.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class TenantInitService
    {
        #region 种子数据（模板租户 / 菜单 / 字典 / 配置 / 角色 / 导入配置）

        /// <summary>
        /// 确保模板租户存在，并且已经有基础数据（老库升级时把当前平台默认租户的数据拷一份过去）
        /// </summary>
        public static void EnsureTemplateTenant(ISqlSugarClient db)
        {
            var template = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => x.Code == TemplateTenantCode && !x.IsDeleted)
                .First();

            if (template is null)
            {
                template = new SysTenant
                {
                    Id = YitIdHelper.NextId(),
                    Code = TemplateTenantCode,
                    Name = "基础数据模板",
                    TenantId = TemplateTenantCode,
                    DbType = "PostgreSQL",
                    Status = SysTenantEnum.Enabled,
                    IsSystem = true,
                    // 内置模板租户固定永久有效：它只是新租户的初始化来源，天然不该“到期”；
                    // 也不写到期时间，否则界面上会出现一个会过期的模板租户（见 SysTenant.IsPermanent）。
                    IsPermanent = true,
                    ExpireTime = null,
                    Remark = "平台维护的租户基础数据模板：租户审核通过后按它初始化菜单/系统配置/数据字典/导入配置。",
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                };

                db.Insertable(template).ExecuteCommand();
                LogSaveHelper.LogSysData($"已创建模板租户 {TemplateTenantCode}", "TenantInit");
            }
            else
            {
                // 存量库自愈：模板租户必须是「系统内置 + 永久有效」。
                // 老版本给它写过 50 年有效期，界面上就会显示成一个会过期的模板租户，
                // 这里每次启动顺手纠正（只改这三列，不动名称/备注等人工维护内容）。
                if (!template.IsSystem || !template.IsPermanent || template.ExpireTime is not null)
                {
                    template.IsSystem = true;
                    template.IsPermanent = true;
                    template.ExpireTime = null;
                    db.Updateable(template)
                        .UpdateColumns(x => new { x.IsSystem, x.IsPermanent, x.ExpireTime })
                        .ExecuteCommand();
                    LogSaveHelper.LogSysData($"模板租户 {TemplateTenantCode} 已纠正为“系统内置 · 永久有效”", "TenantInit");
                }
            }

            var hasTemplateMenus = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == TemplateTenantCode && !x.IsDeleted)
                .Any();

            if (hasTemplateMenus)
            {
                return;
            }

            // 首次创建：把平台默认租户（DBConfigHelper.DefaultCode）的现有数据当基线拷进模板
            var source = DBConfigHelper.DefaultCode;
            if (string.IsNullOrWhiteSpace(source) || string.Equals(source, TemplateTenantCode, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var sourceMenus = db.Queryable<SysMenu>().IgnoreAllFilters().Where(x => x.TenantId == source && !x.IsDeleted).Any();
            if (!sourceMenus)
            {
                LogSaveHelper.LogSaveError($"模板租户 {TemplateTenantCode} 暂无基线可拷贝：默认租户 {source} 没有菜单数据", "TenantInit");
                return;
            }

            CopyMenus(db, source, TemplateTenantCode, 1);
            CopyConfigs(db, source, TemplateTenantCode, 1);
            CopyDbConnections(db, source, TemplateTenantCode, 1);
            CopyParamTypes(db, source, TemplateTenantCode, 1);
            CopyParams(db, source, TemplateTenantCode, 1);
            CopyImportConfigs(db, source, TemplateTenantCode, 1);
            // 流水号规则 / 应用配置也是新租户要继承的基础数据：模板租户第一次从默认租户拉基线时一起拷
            CopyNumberRules(db, source, TemplateTenantCode, 1);
            CopyApps(db, source, TemplateTenantCode, 1);

            LogSaveHelper.LogSysData($"模板租户 {TemplateTenantCode} 已从 {source} 拷贝基线基础数据", "TenantInit");
        }

        /// <summary>
        /// 确保模板租户里至少有一个「租户管理员」角色，并授予模板的全部菜单（幂等）
        /// </summary>
        /// <remarks>
        /// 「基础数据 · 租户角色」页维护的就是模板租户的角色：这一页如果一条都没有，
        /// 平台管理员既不知道能初始化出什么角色，租户审核通过时也拷不到任何角色。
        /// 这里补一个内置的「租户管理员」作为基线（有菜单授权才补授权，不覆盖平台已改过的授权）。
        /// </remarks>
        public static void EnsureTemplateRoles(ISqlSugarClient db)
        {
            var menuIds = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == TemplateTenantCode && !x.IsDeleted)
                .Select(x => x.Id)
                .ToList();

            if (menuIds.Count == 0)
            {
                // 模板还没有菜单：等 EnsureTemplateTenant 把基线拷进来再来（下次启动会补到）
                return;
            }

            var role = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == TemplateTenantCode && !x.IsDeleted && x.Name == TenantAdminRoleName)
                .First();

            if (role is null)
            {
                role = new SysRole
                {
                    Id = YitIdHelper.NextId(),
                    Name = TenantAdminRoleName,
                    IsSys = false,
                    IsSuperAdmin = true,
                    RoleType = SysRoleTypeEnum.TenantRole,
                    TenantId = TemplateTenantCode,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                };

                db.Insertable(role).ExecuteCommand();
                LogSaveHelper.LogSysData($"模板租户 {TemplateTenantCode} 已补齐角色「{TenantAdminRoleName}」", "TenantInit");
            }

            var granted = db.Queryable<SysRolePermission>()
                .IgnoreAllFilters()
                .Where(x => x.MstId == role.Id && !x.IsDeleted)
                .Select(x => x.MenuId)
                .ToList()
                .ToHashSet();

            var added = 0;
            foreach (var menuId in menuIds.Where(x => !granted.Contains(x)))
            {
                db.Insertable(new SysRolePermission
                {
                    Id = YitIdHelper.NextId(),
                    MstId = role.Id,
                    MenuId = menuId,
                    TenantId = TemplateTenantCode,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                }).ExecuteCommand();

                added++;
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"模板租户 {TemplateTenantCode} 角色「{TenantAdminRoleName}」补齐菜单授权 +{added} 条", "TenantInit");
            }
        }

        /// <summary>
        /// 给每个存量租户的「超管角色」补齐本租户全部菜单授权（幂等，只加不删）
        /// </summary>
        /// <remarks>
        /// 背景：左侧导航的菜单可见性来自登录令牌里的 MenuIds（角色授权行 × 菜单），
        /// 平台后来新增的菜单（例如「租户配置」sys_tenant_config）只有在「新建租户」时从模板拷过去才会带授权，
        /// 存量租户的超管角色不会自动补；结果就是菜单行已经补进库、租户登录后仍然看不到入口。
        /// 这里对每个未删除租户里 IsSuperAdmin 的租户角色做一次差集补授权：只插缺的行，
        /// 不动平台手工调整过的授权（不做删除、不做覆盖）。
        /// </remarks>
        /// <returns>本次补授权的行数</returns>
        public static int EnsureTenantAdminMenus(ISqlSugarClient db)
        {
            var tenantCodes = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (tenantCodes.Count == 0)
            {
                return 0;
            }

            var roles = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.IsSuperAdmin && x.RoleType == SysRoleTypeEnum.TenantRole)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x.TenantId) && tenantCodes.Contains(x.TenantId!))
                .ToList();

            if (roles.Count == 0)
            {
                return 0;
            }

            var menuIdsByTenant = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => new { x.Id, x.TenantId })
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x.TenantId) && tenantCodes.Contains(x.TenantId!))
                .GroupBy(x => x.TenantId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Select(y => y.Id).ToList(), StringComparer.OrdinalIgnoreCase);

            var total = 0;

            foreach (var role in roles)
            {
                var tenantCode = role.TenantId!;

                if (!menuIdsByTenant.TryGetValue(tenantCode, out var menuIds) || menuIds.Count == 0)
                {
                    continue;
                }

                var granted = db.Queryable<SysRolePermission>()
                    .IgnoreAllFilters()
                    .Where(x => x.MstId == role.Id && !x.IsDeleted)
                    .Select(x => x.MenuId)
                    .ToList()
                    .ToHashSet();

                var missing = menuIds.Where(x => !granted.Contains(x)).ToList();
                if (missing.Count == 0)
                {
                    continue;
                }

                foreach (var menuId in missing)
                {
                    db.Insertable(new SysRolePermission
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = role.Id,
                        MenuId = menuId,
                        TenantId = tenantCode,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1,
                    }).ExecuteCommand();
                }

                total += missing.Count;
                LogSaveHelper.LogSysData($"租户 {tenantCode} 超管角色「{role.Name}」补齐菜单授权 +{missing.Count} 条", "TenantInit");
            }

            return total;
        }

        /// <summary>拷贝菜单（树形，按 MstId 重建父子关系；同编码已存在则复用）</summary>
        private static int CopyMenus(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .OrderBy(x => x.OrderNo)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .ToList()
                .GroupBy(x => x.Code ?? string.Empty)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            var byParent = rows.GroupBy(x => x.MstId).ToDictionary(x => x.Key, x => x.OrderBy(y => y.OrderNo).ToList());
            var known = new HashSet<decimal>(rows.Select(x => x.Id));
            var inserted = 0;

            decimal CopyOne(SysMenu row, decimal newParentId)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length > 0 && existing.TryGetValue(code, out var found))
                {
                    return found.Id;
                }

                var newRow = new SysMenu
                {
                    Id = YitIdHelper.NextId(),
                    MstId = newParentId,
                    Code = code,
                    Name = row.Name,
                    PermissionCode = row.PermissionCode,
                    Description = row.Description,
                    Path = row.Path,
                    Icon = row.Icon,
                    Type = row.Type,
                    IsCustom = row.IsCustom,
                    IsVisible = row.IsVisible,
                    OrderNo = row.OrderNo,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(newRow).ExecuteCommand();
                if (code.Length > 0)
                {
                    existing[code] = newRow;
                }

                inserted++;
                return newRow.Id;
            }

            void Walk(decimal oldParentId, decimal newParentId)
            {
                if (!byParent.TryGetValue(oldParentId, out var children))
                {
                    return;
                }

                foreach (var child in children)
                {
                    Walk(child.Id, CopyOne(child, newParentId));
                }
            }

            Walk(0, 0);

            // 父节点已不存在（脏数据）的行当根节点处理，避免整棵子树丢失
            foreach (var orphan in rows.Where(x => !known.Contains(x.MstId)))
            {
                CopyOne(orphan, 0);
            }

            return inserted;
        }

        /// <summary>
        /// 拷贝租户角色及其菜单授权（按角色名判重；授权按菜单编码映射到目标租户对应的菜单行）
        /// </summary>
        /// <remarks>
        /// 角色主键是雪花号、菜单主键也是雪花号，两边不可能相同，所以授权必须按「菜单编码」映射，
        /// 不能直接把模板的 MenuId 抄过去（否则新租户的授权会指向模板租户的菜单行，等于没授权）。
        /// </remarks>
        private static (int Roles, int Permissions) CopyRoles(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var roles = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (roles.Count == 0)
            {
                return (0, 0);
            }

            // 模板菜单 Id → 编码
            var sourceMenuCodes = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .Select(x => new { x.Id, x.Code })
                .ToList()
                .ToDictionary(x => x.Id, x => x.Code ?? string.Empty);

            // 目标租户 菜单编码 → Id
            var targetMenuIds = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => new { x.Id, x.Code })
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x.Code))
                .GroupBy(x => x.Code!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First().Id, StringComparer.OrdinalIgnoreCase);

            var existing = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .ToList()
                .GroupBy(x => (x.Name ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            var roleInserted = 0;
            var permissionInserted = 0;

            foreach (var role in roles)
            {
                var name = (role.Name ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                if (!existing.TryGetValue(name, out var targetRole))
                {
                    targetRole = new SysRole
                    {
                        Id = YitIdHelper.NextId(),
                        Name = name,
                        IsSys = role.IsSys,
                        IsSuperAdmin = role.IsSuperAdmin,
                        // 租户手里只放租户角色：模板里就算有平台角色也不会被拷成平台角色
                        RoleType = SysRoleTypeEnum.TenantRole,
                        TenantId = target,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = operatorId,
                    };

                    db.Insertable(targetRole).ExecuteCommand();
                    existing[name] = targetRole;
                    roleInserted++;
                }

                var grants = db.Queryable<SysRolePermission>()
                    .IgnoreAllFilters()
                    .Where(x => x.MstId == role.Id && !x.IsDeleted)
                    .Select(x => x.MenuId)
                    .ToList();

                if (grants.Count == 0)
                {
                    continue;
                }

                var have = db.Queryable<SysRolePermission>()
                    .IgnoreAllFilters()
                    .Where(x => x.MstId == targetRole.Id && !x.IsDeleted)
                    .Select(x => x.MenuId)
                    .ToList()
                    .ToHashSet();

                foreach (var menuId in grants)
                {
                    if (!sourceMenuCodes.TryGetValue(menuId, out var code) || string.IsNullOrWhiteSpace(code))
                    {
                        continue;
                    }

                    if (!targetMenuIds.TryGetValue(code, out var targetMenuId) || !have.Add(targetMenuId))
                    {
                        continue;
                    }

                    db.Insertable(new SysRolePermission
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = targetRole.Id,
                        MenuId = targetMenuId,
                        TenantId = target,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = operatorId,
                    }).ExecuteCommand();

                    permissionInserted++;
                }
            }

            return (roleInserted, permissionInserted);
        }

        /// <summary>拷贝系统配置（按键值编码去重）</summary>
        private static int CopyConfigs(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            foreach (var row in rows)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length == 0)
                {
                    continue;
                }

                // 登录验证码开关不按模板拷：它是安全策略，应当跟随平台行（SYS_CONFIG.tenantid=PLATFORM）。
                // 模板里存的是“建模板那天”的值，整份拷给新租户会出现「平台已关闭验证码、新租户仍然要填」，
                // 表现就是租户管理员明明用默认密码 Tenant@2026 也登不进去（登录先被验证码挡住）。
                // 不拷这一行 → 新租户按平台行取值；租户管理员登录后仍可在「租户配置」里单独开关。
                if (string.Equals(code, LoginCaptchaConfigCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 默认密码 / JWT 超时以前不拷（怕新租户凭空多出「自己的行」，此后平台再改就不跟随）。
                // 现在按「租户配置初始化」的要求整份拷：新租户从模板（DBSeedService.EnsureTemplateConfigs 维护的出厂值）
                // 拿到自己的一份，租户管理员在「租户配置 → 安全设置」里看到的就是本租户的值、可以直接改；
                // 想重新跟随平台时把输入框清空保存即可（服务端会删掉本作用域的行）。
                if (!existing.Add(code))
                {
                    continue;
                }

                db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = row.Name,
                    Value = row.Value,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                inserted++;
            }

            return inserted;
        }

        /// <summary>拷贝流水号规则（按规则编码去重；新租户从起始序号开始，不继承模板已消耗的号段）</summary>
        private static int CopyNumberRules(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysNumberRule>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysNumberRule>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            foreach (var row in rows)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length == 0 || !existing.Add(code))
                {
                    continue;
                }

                db.Insertable(new SysNumberRule
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = row.Name,
                    Prefix = row.Prefix,
                    Suffix = row.Suffix,
                    DateFormat = row.DateFormat,
                    SequenceDigit = row.SequenceDigit,
                    StartSequence = row.StartSequence,
                    ResetType = row.ResetType,
                    Description = row.Description,
                    // 新租户从起始号开始：不拷模板租户的 LastNumber / NowSeq，否则第一次取号就接着模板的号段走
                    LastNumber = string.Empty,
                    NowSeq = 0,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                inserted++;
            }

            return inserted;
        }

        /// <summary>拷贝应用配置（前端服务清单，按应用编码去重）</summary>
        private static int CopyApps(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            foreach (var row in rows)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length == 0 || !existing.Add(code))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = row.Name,
                    AppType = row.AppType,
                    Url = row.Url,
                    HomePath = row.HomePath,
                    IsDefault = row.IsDefault,
                    Description = row.Description,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                inserted++;
            }

            return inserted;
        }

        /// <summary>拷贝字典类型（两层：分类 → 类型，按 MstId 重建父子关系）</summary>
        private static int CopyParamTypes(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .ToList()
                .GroupBy(x => x.Code ?? string.Empty)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            var inserted = 0;

            decimal CopyOne(SysParamType row, decimal newParentId)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length > 0 && existing.TryGetValue(code, out var found))
                {
                    return found.Id;
                }

                var newRow = new SysParamType
                {
                    Id = YitIdHelper.NextId(),
                    MstId = newParentId,
                    Code = code,
                    Name = row.Name,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(newRow).ExecuteCommand();
                if (code.Length > 0)
                {
                    existing[code] = newRow;
                }

                inserted++;
                return newRow.Id;
            }

            // 先拷根（分类），再拷子级（枚举类型）
            foreach (var root in rows.Where(x => x.MstId == 0))
            {
                var newRootId = CopyOne(root, 0);
                foreach (var child in rows.Where(x => x.MstId == root.Id))
                {
                    CopyOne(child, newRootId);
                }
            }

            // 兜底：父级不在同一租户里的孤儿行也补上（按根处理）
            foreach (var orphan in rows.Where(x => x.MstId != 0 && !rows.Any(y => y.Id == x.MstId)))
            {
                CopyOne(orphan, 0);
            }

            return inserted;
        }

        /// <summary>拷贝字典项（MstId 指向类型，类型 id 需要按新租户重新映射）</summary>
        private static int CopyParams(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysParam>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var sourceTypes = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            var targetTypes = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .ToList()
                .GroupBy(x => x.Code ?? string.Empty)
                .ToDictionary(x => x.Key, x => x.First().Id, StringComparer.OrdinalIgnoreCase);

            var typeMap = new Dictionary<decimal, decimal>();
            foreach (var type in sourceTypes)
            {
                var code = type.Code ?? string.Empty;
                if (code.Length > 0 && targetTypes.TryGetValue(code, out var newId))
                {
                    typeMap[type.Id] = newId;
                }
            }

            // 主键是 decimal：从库里读出来带小数位（如 866473856471109.0），
            // 而按类型映射算出的 id 是整数值（866473856471109）；直接拼字符串比较会对不上，
            // 于是每次都判定“字典项不存在”，反复初始化就插出一份又一份重复数据。
            static decimal NormalizeId(decimal id) => decimal.Truncate(id);

            var existing = db.Queryable<SysParam>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => new { x.MstId, x.Code })
                .ToList()
                .Select(x => (MstId: NormalizeId(x.MstId), Code: x.Code ?? string.Empty))
                .ToHashSet();

            var inserted = 0;
            foreach (var row in rows)
            {
                if (!typeMap.TryGetValue(row.MstId, out var newMstId))
                {
                    continue;
                }

                var key = (MstId: NormalizeId(newMstId), Code: row.Code ?? string.Empty);
                if (!existing.Add(key))
                {
                    continue;
                }

                db.Insertable(new SysParam
                {
                    Id = YitIdHelper.NextId(),
                    MstId = newMstId,
                    Code = row.Code,
                    Name = row.Name,
                    Value = row.Value,
                    Description = row.Description,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                inserted++;
            }

            LogSaveHelper.LogSysData($"CopyParams {source}->{target}: rows={rows.Count} inserted={inserted}", "TenantInit");
            return inserted;
        }

        /// <summary>拷贝导入导出配置（含明细列；明细的 MstId 指向新配置 id）</summary>
        private static int CopyImportConfigs(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            var rows = db.Queryable<SysImportConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysImportConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .ToList()
                .GroupBy(x => x.Code ?? string.Empty)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            foreach (var row in rows)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length == 0)
                {
                    continue;
                }

                if (existing.TryGetValue(code, out var found))
                {
                    // 配置已经拷过，明细列可能缺失（例如上次只拷了一半），按需补齐
                    CopyImportFields(db, row.Id, found.Id, target, operatorId);
                    continue;
                }

                var newRow = new SysImportConfig
                {
                    Id = YitIdHelper.NextId(),
                    MstId = 0,
                    Code = code,
                    Name = row.Name,
                    Entity = row.Entity,
                    SheetName = row.SheetName,
                    Type = row.Type,
                    ParentEntity = row.ParentEntity,
                    ParentField = row.ParentField,
                    ParentMatchField = row.ParentMatchField,
                    ParentKeyTitle = row.ParentKeyTitle,
                    MatchField = row.MatchField,
                    AllowUpdate = row.AllowUpdate,
                    ShowButtons = row.ShowButtons,
                    ImportEnabled = row.ImportEnabled,
                    ExportEnabled = row.ExportEnabled,
                    Remark = row.Remark,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(newRow).ExecuteCommand();
                existing[code] = newRow;
                inserted++;

                CopyImportFields(db, row.Id, newRow.Id, target, operatorId);
            }

            return inserted;
        }

        /// <summary>拷贝导入配置的明细列</summary>
        private static void CopyImportFields(ISqlSugarClient db, decimal sourceConfigId, decimal targetConfigId, string target, decimal operatorId)
        {
            var fields = db.Queryable<SysImportConfigField>()
                .IgnoreAllFilters()
                .Where(x => x.MstId == sourceConfigId && !x.IsDeleted)
                .ToList();

            if (fields.Count == 0)
            {
                return;
            }

            var existing = db.Queryable<SysImportConfigField>()
                .IgnoreAllFilters()
                .Where(x => x.MstId == targetConfigId && !x.IsDeleted)
                .Select(x => x.Column)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var field in fields)
            {
                var column = field.Column ?? string.Empty;
                if (!existing.Add(column))
                {
                    continue;
                }

                db.Insertable(new SysImportConfigField
                {
                    Id = YitIdHelper.NextId(),
                    MstId = targetConfigId,
                    Column = column,
                    Title = field.Title,
                    Required = field.Required,
                    OrderNo = field.OrderNo,
                    DefaultValue = field.DefaultValue,
                    Options = field.Options,
                    DictType = field.DictType,
                    Remark = field.Remark,
                    TenantId = target,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();
            }
        }

        /// <summary>
        /// 确保租户有一个可登录的管理员账号（角色 + 账号 + 关联 + 全部菜单授权）
        /// </summary>
        private static void EnsureTenantAdmin(ISqlSugarClient db, string tenantCode, decimal operatorId)
        {
            var role = db.Queryable<SysRole>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == tenantCode && !x.IsDeleted && x.Name == TenantAdminRoleName)
                .First();

            if (role is null)
            {
                role = new SysRole
                {
                    Id = YitIdHelper.NextId(),
                    Name = TenantAdminRoleName,
                    IsSys = false,
                    IsSuperAdmin = true,
                    RoleType = SysRoleTypeEnum.TenantRole,
                    TenantId = tenantCode,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(role).ExecuteCommand();
            }

            // 管理员账号 = 租户编号 + Admin（例：租户编号 GFGG → 账号 GFGGAdmin）
            var account = $"{tenantCode}{AdminAccountSuffix}";
            var user = db.Queryable<SysUser>()
                .IgnoreAllFilters()
                .Where(x => x.UserCode == account && !x.IsDeleted)
                .First();

            if (user is null)
            {
                // 升级兼容：老版本建的是「租户编号小写 + admin」（如 gfggadmin）。
                // 命中就改写账号名（密码、角色关联、登录历史都保留），而不是再建一个管理员出来。
                var legacyAccount = $"{tenantCode.ToLowerInvariant()}{LegacyAdminAccountSuffix}";
                user = db.Queryable<SysUser>()
                    .IgnoreAllFilters()
                    .Where(x => x.UserCode == legacyAccount && !x.IsDeleted)
                    .First();

                if (user is not null)
                {
                    db.Updateable<SysUser>()
                        .SetColumns(x => new SysUser { UserCode = account })
                        .Where(x => x.Id == user.Id)
                        .ExecuteCommand();

                    user.UserCode = account;
                    LogSaveHelper.LogSysData($"租户 {tenantCode} 管理员账号已由 {legacyAccount} 升级为 {account}", "TenantInit");
                }
            }

            if (user is null)
            {
                user = new SysUser
                {
                    Id = YitIdHelper.NextId(),
                    UserCode = account,
                    UserName = $"{tenantCode} 管理员",
                    NickName = $"{tenantCode} 管理员",
                    Password = PasswordHelper.HashPassword(AdminDefaultPassword),
                    TenantId = tenantCode,
                    OrgId = 0,
                    Status = SysUserEnum.Normal,
                    UserType = SysUserTypeEnum.TenantUser,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(user).ExecuteCommand();
            }

            var linked = db.Queryable<SysRoleUser>()
                .IgnoreAllFilters()
                .Where(x => x.UserId == user.Id && x.RoleId == role.Id && !x.IsDeleted)
                .Any();

            if (!linked)
            {
                db.Insertable(new SysRoleUser
                {
                    Id = YitIdHelper.NextId(),
                    UserId = user.Id,
                    RoleId = role.Id,
                    TenantId = tenantCode,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();
            }

            // 新租户的管理员默认拥有本租户全部菜单（含按钮），否则登录进去侧边栏是空的
            var menuIds = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == tenantCode && !x.IsDeleted)
                .Select(x => x.Id)
                .ToList();

            var granted = db.Queryable<SysRolePermission>()
                .IgnoreAllFilters()
                .Where(x => x.MstId == role.Id && !x.IsDeleted)
                .Select(x => x.MenuId)
                .ToList()
                .ToHashSet();

            foreach (var menuId in menuIds.Where(x => !granted.Contains(x)))
            {
                db.Insertable(new SysRolePermission
                {
                    Id = YitIdHelper.NextId(),
                    MstId = role.Id,
                    MenuId = menuId,
                    TenantId = tenantCode,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();
            }
        }

        #endregion
    }
}
