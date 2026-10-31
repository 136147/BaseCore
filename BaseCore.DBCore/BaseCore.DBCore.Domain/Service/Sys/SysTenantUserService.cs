using Furion.DatabaseAccessor;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

	/// <summary>
	/// 租户-用户授权服务
	/// </summary>
	public class SysTenantUserService : BaseServiceT<SysTenantUser, SysTenantUserSaveDto, SysTenantUserOutDto, SysTenantUserSearchDto>, ISysTenantUserService
	{
        /// <summary>
        /// 检查是否有有权限访问当前租户
        /// </summary>
        /// <returns></returns>
        public async Task<bool> CheckUserHasPermision()
        {
            var result = false;

            var userId = UserContextService.UserId;
            var tenantCode = UserContextService.TenantId;

            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                return false;
            }

            // SysTenantUser.TenantDbId 存的是租户表主键（Id），不是租户编码。
            // 原实现直接拿租户编码做 ToDecimalN()（"DEFAULT" → 0）去比较，校验永远不成立。
            var tenantDbId = await Db.Queryable<SysTenant>()
                .Where(x => x.Code == tenantCode)
                .Select(x => x.Id)
                .FirstAsync();

            // 检查用户是否有权限访问当前租户
            result = tenantDbId > 0 && await Db.Queryable<SysTenantUser>()
                .Where((x) => x.UserId == userId && x.TenantDbId == tenantDbId)
                .NotDel()
                .AnyAsync();

            // 检查该用户是否是超级管理员，如果是超级管理员则直接返回true
            // 注意：必须比较 SysRoleUser.UserId（用户ID），原实现误比较了 SysRoleUser.Id（关系行主键），导致兜底永远不成立
            if (!result && await Db.Queryable<SysRoleUser>()
                .LeftJoin<SysRole>((x, y) => x.RoleId == y.Id)
                .Where((x, y) => x.UserId == userId && y.IsSuperAdmin)
                .AnyAsync())
            {
                return true;
            }

            return result;
        }

    }

	public interface ISysTenantUserService : IBaseServiceT<SysTenantUser, SysTenantUserSaveDto, SysTenantUserOutDto, SysTenantUserSearchDto>
	{
        Task<bool> CheckUserHasPermision();

    }

}
