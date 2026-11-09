namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台角色管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台角色", Description = "平台角色管理")]
    public class PlatRoleController(IPlatRoleService PlatRoleService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatRoleSaveDto data)
        {
            return await PlatRoleService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatRoleService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatRoleOutDto> Get(IdRequest request)
        {
            return await PlatRoleService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatRoleOutDto>> List(PlatRoleSearchDto data)
        {
            return await PlatRoleService.GetPageListAsync(data, false);
        }

        [HttpPost]
        public async Task<bool> Upd(PlatRoleSaveDto data)
        {
            return await PlatRoleService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatRoleSaveDto> data)
        {
            return await PlatRoleService.UpdsAsync(data.Datas);
        }
    }
}
