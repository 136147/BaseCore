using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 授权服务
    /// </summary>
    public class SysPermisionService(ISysUserPermissionService SysUserPermissionService,
        ISysMenuService SysMenuService,
        UserContextService UserContextService,
        ISysRoleUserService SysRoleUserService,
        ISysRolePermissionService SysRolePermissionService) : ISysPermisionService
    {
        /// <summary>
        /// 获取用户现有的权限的菜单列表
        /// </summary>
        /// <returns></returns>
        public async Task<List<SysMenuOutDto>> GetUserMenus()
        {
            var result = new List<SysMenuOutDto>();

            // 获取当前用户的所属角色Id列表
            var roleInfo = await SysRoleUserService.GetRoleIdsByUserId(UserContextService.UserId);

            if (roleInfo.IsSuperAdmin)
            {
                // 返回全部菜单
                result = await SysMenuService.GetListAsync(new SysMenuSearchDto { All = true});
            }
            else
            {            
                // 合并用户权限和角色的菜单ID
                var userPermissions = await SysUserPermissionService.GetUserPermissions();
                var rolePermissions = await SysRolePermissionService.GetRolePermissions(roleInfo.Ids);

                var allMenuIds = new HashSet<decimal>(userPermissions);
                allMenuIds.UnionWith(rolePermissions);

                result = await SysMenuService.GetListByIdsAsync(allMenuIds.ToList());

            }

            return result;
        }

    }

    /// <summary>
    /// 获取用户现有的权限的菜单列表
    /// </summary>
    public interface ISysPermisionService : IScoped
    {
        Task<List<SysMenuOutDto>> GetUserMenus();
    }

}
