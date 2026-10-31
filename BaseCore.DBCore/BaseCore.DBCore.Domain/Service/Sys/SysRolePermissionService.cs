using BaseCore.DBCore.ViewModel;
using BaseCore.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

	/// <summary>
	/// 角色权限服务
	/// </summary>
	public class SysRolePermissionService(UserCacheService UserCacheService) : BaseMstServiceT<SysRolePermission, SysRolePermissionListSaveDto<SysRolePermissionSaveDto>, SysRolePermissionSaveDto, SysRolePermissionOutDto, SysRolePermissionSearchDto>
		, ISysRolePermissionService
	{
        public async Task<List<SysRolePermissionOutDto>?> GetListByRoleIds(List<decimal> roleIds)
        {
            var result = new List<SysRolePermissionOutDto>();

            result = await GetByMstIds(roleIds);



            return result;
        }

        public override async Task<bool> SaveMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
        {
            await base.SaveMst(data);

            // 查出最新，并存到缓存里
            await SaveCacheData(data.MstId);

            return true;
        }

        public async Task<List<decimal>> GetRolePermissions(List<decimal> roleIds)
        {
            var result = new List<decimal>();

            // 检查缓存
            var cacheDatas = await UserCacheService.GetRolePermisionCache<List<SysRolePermissionOutDto>>(UserContextService.TenantId, UserContextService.UserId);
            if (cacheDatas != null)
            {
                return cacheDatas.Select(x => x.MenuId).ToList();
            }

            result = await Db.Queryable<SysRolePermission>()
                .Where(x => roleIds.Contains(x.MstId))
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
                await UserCacheService.SetRolePermisionCache(UserContextService.TenantId, UserContextService.UserId, latestData);
            }

            return true;
        }


    }
    public interface ISysRolePermissionService : IBaseMstServiceT<SysRolePermission, SysRolePermissionListSaveDto<SysRolePermissionSaveDto>, SysRolePermissionSaveDto, SysRolePermissionOutDto, SysRolePermissionSearchDto>
    {
        Task<List<SysRolePermissionOutDto>?> GetListByRoleIds(List<decimal> roleIds);
        Task<List<decimal>> GetRolePermissions(List<decimal> roleIds);
    }

}
