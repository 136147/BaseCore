namespace BaseCore.Base.Application.Controller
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
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await PlatMenuService.DelByIdsAsync(ids);
        }

        [HttpGet]
        public async Task<PlatMenuOutDto> Get(decimal id)
        {
            return await PlatMenuService.GetByIdAsync(id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMenuOutDto>> List(PlatMenuSearchDto data)
        {
            return await PlatMenuService.GetPageListAsync(data, false);
        }

        /// <summary>
        /// 获取菜单树
        /// </summary>
        [HttpGet]
        public async Task<List<PlatMenuOutDto>> Tree()
        {
            return await PlatMenuService.GetTreeAsync();
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMenuSaveDto data)
        {
            return await PlatMenuService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(List<PlatMenuSaveDto> data)
        {
            return await PlatMenuService.UpdsAsync(data);
        }
    }
}
