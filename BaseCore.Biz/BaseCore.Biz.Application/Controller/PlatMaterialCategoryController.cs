namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台公共数据 · 物料分类
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "公共数据·物料分类", Description = "公共物料的分类树管理")]
    public class PlatMaterialCategoryController(IPlatMaterialCategoryService PlatMaterialCategoryService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatMaterialCategorySaveDto data)
        {
            return await PlatMaterialCategoryService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatMaterialCategoryService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatMaterialCategoryOutDto> Get(IdRequest request)
        {
            return await PlatMaterialCategoryService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMaterialCategoryOutDto>> List(PlatMaterialCategorySearchDto data)
        {
            return await PlatMaterialCategoryService.GetPageListAsync(data, false);
        }

        /// <summary>分类下拉 / 树：一次取全量（按排序号）</summary>
        [HttpPost]
        public async Task<List<PlatMaterialCategoryOutDto>> Options(PlatMaterialCategorySearchDto? data)
        {
            var rows = await PlatMaterialCategoryService.GetListAsync(data ?? new PlatMaterialCategorySearchDto(), false);
            return rows.OrderBy(x => x.OrderNo).ThenBy(x => x.Code).ToList();
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMaterialCategorySaveDto data)
        {
            return await PlatMaterialCategoryService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatMaterialCategorySaveDto> data)
        {
            return await PlatMaterialCategoryService.UpdsAsync(data.Datas);
        }
    }
}
