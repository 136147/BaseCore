using Dm;
using BaseCore.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{


	/// <summary>
	/// 用户权限服务
	/// </summary>
	public class SysUserPermissionService(UserCacheService UserCacheService) : BaseMstServiceT<SysUserPermission, SysUserPermissionListSaveDto<SysUserPermissionSaveDto>, SysUserPermissionSaveDto, SysUserPermissionOutDto, SysUserPermissionSearchDto>
		, ISysUserPermissionService
	{

        public override async Task<bool> SaveMst(SysUserPermissionListSaveDto<SysUserPermissionSaveDto> data)
        {
            await base.SaveMst(data);

			// 查出最新，并存到缓存里
			await SaveCacheData(data.MstId);

            return true;
        }

		/// <summary>
		/// 获取用户权限的菜单ID
		/// </summary>
		/// <returns></returns>
		public async Task<List<decimal>> GetUserPermissions()
		{
			var result = new List<decimal>();

			// 检查缓存
			var cacheDatas = await UserCacheService.GetUserPermisionCache<List<SysUserPermissionOutDto>>(HttpContextHelper.TenantId, HttpContextHelper.UserId);
			if (cacheDatas != null)
			{
				return cacheDatas.Select(x => x.MenuId).ToList();
            }
            result = await Db.Queryable<SysUserPermission>()
				.Where(x => x.MstId == UserContextService.UserId)
				.NotDel()
				.Select(x => x.MenuId)
				.ToListAsync();

            return result;
		}

		private async Task<bool> SaveCacheData(decimal mstId)
		{
            var latestData = await GetByMstId(mstId);
            if (latestData != null)
            {
                await UserCacheService.SetUserPermisionCache(UserContextService.TenantId, UserContextService.UserId, latestData);
            }

			return true;
        }

    }

    public interface ISysUserPermissionService : IBaseMstServiceT<SysUserPermission, SysUserPermissionListSaveDto<SysUserPermissionSaveDto>, SysUserPermissionSaveDto, SysUserPermissionOutDto, SysUserPermissionSearchDto>
    {
        Task<List<decimal>> GetUserPermissions();
    }


}
