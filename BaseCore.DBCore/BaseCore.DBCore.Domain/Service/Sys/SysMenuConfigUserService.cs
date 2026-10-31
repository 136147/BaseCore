using BaseCore.DBCore.ViewModel;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

    /// <summary>
    /// 用户-菜单项配置服务
    /// </summary>
    public class SysMenuConfigUserService : BaseMstServiceT<SysMenuConfigUser, SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto>, SysMenuConfigUserSaveDto, SysMenuConfigUserOutDto, SysMenuConfigUserSearchDto>
        , ISysMenuConfigUserService
    {
        public SysMenuConfigUserService()
        {

        }

        /// <summary>
        /// 根据用户Id获取菜单配置项的菜单配置Id列表
        /// </summary>
        /// <param name="userId"></param>
        /// <returns></returns>
        public async Task<List<decimal>> GetMenuIdByUserId(decimal userId, decimal menuId)
        {
            var result = new List<decimal>();

            var data = await Db.Queryable<SysMenuConfigUser>().NotDel().WithTenant().Where(x => x.MenuId == menuId).WithMstId(userId).Select(x => x.MenuConfigId).ToListAsync();
            if (data != null && data.Any())
            {
                result = data;
            }

            return result;
        }

    }

    public interface ISysMenuConfigUserService : IBaseMstServiceT<SysMenuConfigUser, SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto>, SysMenuConfigUserSaveDto, SysMenuConfigUserOutDto, SysMenuConfigUserSearchDto>
    {
        /// <summary>
        /// 根据用户Id获取菜单配置项的菜单Id列表
        /// </summary>
        /// <param name="userId"></param>
        /// <returns></returns>
        Task<List<decimal>> GetMenuIdByUserId(decimal userId, decimal menuId);

    }

}
