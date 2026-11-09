using BaseCore.Base.Domain;
using Furion.DatabaseAccessor;
using Furion.DynamicApiController;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 用户授权菜单服务
    /// </summary>
    /// <remarks>
    /// S3-4：类名由 <c>SysPermisionController</c> 更正为 <c>SysPermissionController</c>。
    /// 旧路由 <c>/api/SysPermision/**</c> 继续可用（两个 <see cref="RouteAttribute"/>），
    /// 旧权限码 <c>sys_permision:*</c> 在 <c>JwtHandler</c> 里保留为兼容别名，下个大版本再摘。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "用户授权菜单服务", Description = "用户授权菜单服务")]
    [Route("api/SysPermission")]
    [Route("api/SysPermision")]
    public class SysPermissionController(ISysPermisionService SysPermisionService) : IDynamicApiController
    {

        /// <summary>
        /// 获取用户的权限菜单信息
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<SysMenuOutDto>> GetMenuInfos()
        {
            return await SysPermisionService.GetUserMenus();
        }

    }
}
