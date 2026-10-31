using BaseCore.Base.Domain;
using Furion.DatabaseAccessor;
using Furion.DynamicApiController;

namespace BaseCore.Base.Application
{
    /// <summary>
    /// 用户授权菜单服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "用户授权菜单服务", Description = "用户授权菜单服务")]
    public class SysPermisionController(ISysPermisionService SysPermisionService) : IDynamicApiController
    {

        /// <summary>
        /// 获取用户的权限菜单信息
        /// </summary>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<SysMenuOutDto>> GetMenuInfos()
        {
            return await SysPermisionService.GetUserMenus();
        }

    }
}
