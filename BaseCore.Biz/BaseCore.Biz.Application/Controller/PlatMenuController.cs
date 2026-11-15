namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台菜单管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台菜单", Description = "平台菜单管理")]
    public class PlatMenuController(IPlatMenuService PlatMenuService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatMenuSaveDto data)
        {
            return await PlatMenuService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatMenuService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatMenuOutDto> Get(IdRequest request)
        {
            return await PlatMenuService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMenuOutDto>> List(PlatMenuSearchDto data)
        {
            return await PlatMenuService.GetPageListAsync(data, false);
        }

        /// <summary>
        /// 获取菜单树
        /// </summary>
        [HttpPost]
        public async Task<List<PlatMenuOutDto>> Tree()
        {
            return await PlatMenuService.GetTreeAsync();
        }

        /// <summary>
        /// 获取当前登录平台用户可见的导航树（后台界面左侧导航）
        /// </summary>
        /// <remarks>
        /// 平台超管返回全部菜单，其他平台角色按 Token 里的 PlatformMenuIds 过滤并补齐祖先节点。
        /// 动作名不带 Get/List/Add/Upd/Del 前缀，因此不会落到权限码约定上（登录即可访问）。
        /// </remarks>
        [HttpPost]
        public async Task<List<MenuTreeOut>> MyMenus()
        {
            return await PlatMenuService.GetMyMenusAsync();
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMenuSaveDto data)
        {
            return await PlatMenuService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatMenuSaveDto> data)
        {
            return await PlatMenuService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 启用/停用菜单（停用连带整棵子树失效）
        /// </summary>
        /// <remarks>
        /// 权限码 <c>plat_menu:setstatus</c> 在 <c>JwtHandler.CustomActionPermissions</c> 里显式登记。
        /// </remarks>
        [HttpPost]
        public async Task<bool> SetStatus(PlatMenuSetStatusRequest data)
        {
            return await PlatMenuService.SetStatusAsync(data.Id, data.Enabled);
        }
    }
}
