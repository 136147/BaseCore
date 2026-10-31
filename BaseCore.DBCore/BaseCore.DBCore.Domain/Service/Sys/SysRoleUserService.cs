using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

    /// <summary>
    /// SysRoleUser服务
    /// </summary>
    public class SysRoleUserService(SysRoleService SysRoleService) : BaseServiceT<SysRoleUser, SysRoleUserSaveDto, SysRoleUserOutDto, SysRoleUserSearchDto>, ISysRoleUserService
    {
        /// <summary>
        /// 获取用户角色列表
        /// </summary>
        /// <param name="userId"></param>
        /// <returns></returns>
        public async Task<(List<decimal> Ids, bool IsSuperAdmin)> GetRoleIdsByUserId(decimal userId)
        {
            var ids = new List<decimal>();
            var isAdmin = false;

            ids = await Db.Queryable<SysRoleUser>()
                .InnerJoin<SysRole>((x, y) => x.RoleId == y.Id && !y.IsDeleted)
                .Where(x => x.UserId == userId)
                .NotDel()
                // 必须取关系行的 RoleId（角色主键）；取 x.Id 会拿到关系行自身的雪花主键，角色/权限全部错乱
                .Select(x => x.RoleId)
                .ToListAsync();

            isAdmin = await SysRoleService.CheckIsAdmin(ids);
            if (isAdmin)
            {
                return (ids, isAdmin);
            }

            return (ids, isAdmin);
        }

    }

    public interface ISysRoleUserService : IBaseServiceT<SysRoleUser, SysRoleUserSaveDto, SysRoleUserOutDto, SysRoleUserSearchDto>
    {

        /// <summary>
        /// 获取用户角色列表
        /// </summary>
        /// <param name="userId"></param>
        /// <returns></returns>
        Task<(List<decimal> Ids, bool IsSuperAdmin)> GetRoleIdsByUserId(decimal userId);

    }

}
