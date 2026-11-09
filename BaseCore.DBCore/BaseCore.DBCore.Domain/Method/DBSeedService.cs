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

        /// <summary>平台内置角色默认菜单（按角色编码）</summary>
        /// <remarks>
        /// AUDITOR（审计员）：只看租户列表、能在「租户审核」页做审核（通过 / 驳回）；
        /// OPERATOR（运营人员）：租户开通与日常维护（含启用/禁用/有效期）。
        /// 超级管理员不在这里——它按“全部菜单”由系统保证。
        /// </remarks>
        private static readonly Dictionary<string, (string[] MenuCodes, string[] PermissionCodes)> PlatRoleSeeds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["AUDITOR"] = (
                new[] { "plat_tenant", "plat_tenant_list", "plat_tenant_audit" },
                new[] { "plat_tenant:list", "plat_tenant:audit", "plat_tenant:reject" }),
            ["OPERATOR"] = (
                new[] { "plat_tenant", "plat_tenant_list", "plat_tenant_audit" },
                new[]
                {
                    "plat_tenant:list", "plat_tenant:add", "plat_tenant:upd", "plat_tenant:del",
                    "plat_tenant:audit", "plat_tenant:reject", "plat_tenant:disable", "plat_tenant:enable", "plat_tenant:expire"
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
        /// 补齐租户内置「访客」角色在指定租户下的只读权限（全部菜单 + 页签 + 只读按钮）
        /// </summary>
        /// <remarks>
        /// 租户角色的权限行必须带租户归属：内置角色本身是全局的（TenantId 为空），
        /// 但每个租户的菜单是各自一套，所以“访客能看什么”要按租户各存一份。
        /// </remarks>
        public static void EnsureGuestPermissions(ISqlSugarClient db, string tenantId, decimal operatorId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return;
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
                return;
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

            GrantSysMenus(db, guest.Id, readable, tenantId, operatorId);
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

        private static void GrantSysMenus(ISqlSugarClient db, decimal roleId, IReadOnlyCollection<decimal> menuIds, string tenantId, decimal operatorId)
        {
            if (menuIds.Count == 0)
            {
                return;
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
