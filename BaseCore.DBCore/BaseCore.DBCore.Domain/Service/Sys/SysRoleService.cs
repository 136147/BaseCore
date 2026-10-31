using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 角色服务
    /// </summary>
    public class SysRoleService : BaseServiceT<SysRole, SysRoleSaveDto, SysRoleOutDto, SysRoleSearchDto>, ISysRoleService
    {
		public SysRoleService()
		{

		}

		/// <summary>
		/// 检查是否有超级管理员权限
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		public async Task<bool> CheckIsAdmin(List<decimal> ids)
		{
            return await Db.Queryable<SysRole>().NotDel().IsActived().AnyAsync(x => ids.Contains(x.Id) && x.IsSuperAdmin);
        }

	}

	public interface ISysRoleService : IBaseServiceT<SysRole, SysRoleSaveDto, SysRoleOutDto, SysRoleSearchDto>
	{
		/// <summary>
		/// 检查是否有超级管理员权限
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		Task<bool> CheckIsAdmin(List<decimal> ids);
    }
}
