namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台公共数据 · 物料属性（物料扩展）
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "公共数据·物料属性", Description = "公共物料的扩展属性定义管理")]
    public class PlatMaterialAttrController(IPlatMaterialAttrService PlatMaterialAttrService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatMaterialAttrSaveDto data)
        {
            return await PlatMaterialAttrService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatMaterialAttrService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatMaterialAttrOutDto> Get(IdRequest request)
        {
            return await PlatMaterialAttrService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMaterialAttrOutDto>> List(PlatMaterialAttrSearchDto data)
        {
            return await PlatMaterialAttrService.GetPageListAsync(data, false);
        }

        /// <summary>下拉 / 动态表单：按行业或分类取属性定义</summary>
        [HttpPost]
        public async Task<List<PlatMaterialAttrOutDto>> Options(PlatMaterialAttrSearchDto? data)
        {
            var rows = await PlatMaterialAttrService.GetListAsync(data ?? new PlatMaterialAttrSearchDto(), false);
            return rows.OrderBy(x => x.OrderNo).ThenBy(x => x.Code).ToList();
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMaterialAttrSaveDto data)
        {
            return await PlatMaterialAttrService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatMaterialAttrSaveDto> data)
        {
            return await PlatMaterialAttrService.UpdsAsync(data.Datas);
        }
    }
}
