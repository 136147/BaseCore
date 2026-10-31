namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 平台角色权限管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台角色权限", Description = "平台角色菜单授权")]
    public class PlatRolePermissionController(IPlatRolePermissionService PlatRolePermissionService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatRolePermissionSaveDto data)
        {
            return await PlatRolePermissionService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await PlatRolePermissionService.DelByIdsAsync(ids);
        }

        [HttpGet]
        public async Task<PlatRolePermissionOutDto> Get(decimal id)
        {
            return await PlatRolePermissionService.GetByIdAsync(id);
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
        public async Task<bool> Upds(List<PlatRolePermissionSaveDto> data)
        {
            return await PlatRolePermissionService.UpdsAsync(data);
        }

        /// <summary>
        /// 根据角色ID列表获取权限
        /// </summary>
        [HttpPost]
        public async Task<List<PlatRolePermissionOutDto>> GetByRoleIds(List<decimal> roleIds)
        {
            return await PlatRolePermissionService.GetListByRoleIds(roleIds);
        }
    }
}
