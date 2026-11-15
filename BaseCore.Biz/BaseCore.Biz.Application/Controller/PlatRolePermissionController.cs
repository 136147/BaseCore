namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台角色权限管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台角色权限", Description = "平台角色菜单授权")]
    public class PlatRolePermissionController(
        IPlatRolePermissionService PlatRolePermissionService,
        ILoginPermissionCache LoginPermissionCache) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatRolePermissionSaveDto data)
        {
            return await PlatRolePermissionService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatRolePermissionService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatRolePermissionOutDto> Get(IdRequest request)
        {
            return await PlatRolePermissionService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatRolePermissionOutDto>> List(PlatRolePermissionSearchDto data)
        {
            return await PlatRolePermissionService.GetPageListAsync(data, false);
        }

        [HttpPost]
        public async Task<bool> Upd(PlatRolePermissionSaveDto data)
        {
            return await PlatRolePermissionService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatRolePermissionSaveDto> data)
        {
            return await PlatRolePermissionService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 根据角色ID列表获取权限
        /// </summary>
        [HttpPost]
        public async Task<List<PlatRolePermissionOutDto>> GetByRoleIds(RoleIdsRequest request)
        {
            return await PlatRolePermissionService.GetListByRoleIds(request.RoleIds);
        }

        /// <summary>
        /// 平台角色授权弹窗数据：全量平台菜单树（含按钮）+ 该角色已勾选的菜单
        /// </summary>
        /// <param name="request">request body，id 为角色主键</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<RoleAuthorizeOut> AuthorizeMenus(IdRequest request)
        {
            return await PlatRolePermissionService.GetRoleAuthorizeAsync(request.Id);
        }

        /// <summary>
        /// 保存平台角色授权（全量覆盖：传入的菜单主键就是保存后该角色的全部授权）
        /// </summary>
        /// <param name="data">角色主键 + 勾选的菜单主键</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveAuthorizeMenus(RoleAuthorizeSaveDto data)
        {
            var ok = await PlatRolePermissionService.SaveRoleAuthorizeAsync(data);

            if (ok && data is not null && data.RoleId > 0)
            {
                // 平台权限码同样是登录时快照：保存后立即刷新该平台角色下用户的登录缓存
                await LoginPermissionCache.RefreshByPlatRoleAsync(data.RoleId);
            }

            return ok;
        }
    }
}
