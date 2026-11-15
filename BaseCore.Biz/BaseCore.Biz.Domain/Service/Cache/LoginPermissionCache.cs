using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using Furion.DependencyInjection;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 登录会话权限码刷新器（<see cref="ILoginPermissionCache"/> 的默认实现）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 角色授权一改，就要把「这个角色下的用户」已登录会话里的权限码快照刷成最新。
    /// 不刷新的后果：被授权的用户继续拿到 403（「未授权访问接口 xxx，请联系管理员授权」），
    /// 被回收权限的用户则还能继续用旧权限——直到他们重新登录为止。
    /// </para>
    /// <para>
    /// 刷新口径必须与登录时**完全一致**，否则会刷出一个和重新登录不同的结果：
    /// 角色集合 → 授权行（SYS_ROLE_PERMISSION / PLAT_ROLE_PERMISSION）→ 菜单主键 →
    /// <c>SysMenuService.GetPermissionCodesByIds</c>（只取「按钮 + 可见 + 启用 + 父级未停用」的权限码）。
    /// 超级管理员不看权限码（<c>JwtHandler</c> 直接放行），所以跳过，不必写缓存。
    /// </para>
    /// </remarks>
    public class LoginPermissionCache(
        LoginCacheService LoginCacheService,
        ISysMenuService SysMenuService,
        ISysRoleUserService SysRoleUserService,
        ISysRolePermissionService SysRolePermissionService,
        IPlatRoleUserService PlatRoleUserService,
        IPlatRolePermissionService PlatRolePermissionService) : ILoginPermissionCache, IScoped
    {
        /// <summary>平台身份的登录缓存租户编码（与 <c>PlatAuthService</c> 写缓存时一致）</summary>
        private const string PlatformTenantId = "PLATFORM";

        /// <inheritdoc />
        public async Task<int> RefreshByRoleAsync(decimal roleId, CancellationToken cancellationToken = default)
        {
            if (roleId <= 0)
            {
                return 0;
            }

            var tenantId = HttpContextHelper.DataTenantId;
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return 0;
            }

            List<decimal> userIds;
            using (var db = ConnInit.GetDbNew())
            {
                // 注意：这里**不能**加 .WithTenant()。系统内置角色（如「访客」）的角色行与关系行
                // TenantId 都是空串，加上租户过滤会一个用户都查不到，刷新就变成空转（403 依旧）。
                // 角色主键是雪花 id，全局唯一，按角色反查用户不会串租户。
                userIds = await db.Queryable<SysRoleUser>()
                    .NotDel()
                    .Where(x => x.RoleId == roleId)
                    .Select(x => x.UserId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
            }

            var updated = 0;

            foreach (var userId in userIds.Where(x => x > 0))
            {
                var (roleIds, isSuperAdmin) = await SysRoleUserService.GetRoleIdsByUserId(userId);
                if (isSuperAdmin || roleIds.Count == 0)
                {
                    continue;
                }

                // 与登录时（AuthService）完全同一套调用：角色 → 授权行 → 菜单主键 → 权限码。
                // 自己写 SQL 复算很容易漏掉服务层的租户/软删口径，刷出来的权限码会和重新登录不一致。
                var permissions = await SysRolePermissionService.GetListByRoleIds(roleIds) ?? new List<SysRolePermissionOutDto>();
                var menuIds = permissions.Select(x => x.MenuId).Where(x => x > 0).Distinct().ToList();

                var codes = await SysMenuService.GetPermissionCodesByIds(menuIds);

                updated += await LoginCacheService.RefreshUserPermissionCodesAsync(tenantId, userId, codes);
            }

            return updated;
        }

        /// <inheritdoc />
        public async Task<int> RefreshByPlatRoleAsync(decimal platRoleId, CancellationToken cancellationToken = default)
        {
            if (platRoleId <= 0)
            {
                return 0;
            }

            List<decimal> userIds;
            using (var db = ConnInit.GetDbNew())
            {
                // 平台关系行的 TenantId 是 "PLATFORM"，按当前请求租户过滤同样查不到人，这里一并不带租户条件
                userIds = await db.Queryable<PlatRoleUser>()
                    .NotDel()
                    .Where(x => x.RoleId == platRoleId)
                    .Select(x => x.UserId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
            }

            var updated = 0;

            foreach (var userId in userIds.Where(x => x > 0))
            {
                var roleIds = await PlatRoleUserService.GetRoleIdsByUserId(userId);
                if (roleIds.Count == 0)
                {
                    continue;
                }

                var permissions = await PlatRolePermissionService.GetListByRoleIds(roleIds);
                var codes = (permissions ?? new List<PlatRolePermissionOutDto>())
                    .Select(x => x.PermissionCode)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                updated += await LoginCacheService.RefreshUserPermissionCodesAsync(PlatformTenantId, userId, codes);
            }

            return updated;
        }
    }
}
