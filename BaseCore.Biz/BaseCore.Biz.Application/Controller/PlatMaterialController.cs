namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台公共数据 · 物料信息
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "公共数据·物料", Description = "跨行业公共物料主数据管理")]
    public class PlatMaterialController(IPlatMaterialService PlatMaterialService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatMaterialSaveDto data)
        {
            return await PlatMaterialService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatMaterialService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatMaterialOutDto> Get(IdRequest request)
        {
            return await PlatMaterialService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMaterialOutDto>> List(PlatMaterialSearchDto data)
        {
            return await PlatMaterialService.GetPageListAsync(data, false);
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMaterialSaveDto data)
        {
            return await PlatMaterialService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatMaterialSaveDto> data)
        {
            return await PlatMaterialService.UpdsAsync(data.Datas);
        }
    }
}
