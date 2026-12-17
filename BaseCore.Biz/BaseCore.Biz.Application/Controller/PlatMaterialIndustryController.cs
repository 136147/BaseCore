namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台公共数据 · 行业包
    /// </summary>
    /// <remarks>
    /// 控制器名必须保持 Plat 前缀：JwtHandler 会拦「非平台身份访问 Plat* 接口」（403），
    /// 权限码也按控制器名推导成 plat_material_industry:list/add/upd/del。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "公共数据·行业包", Description = "跨行业物料数据的行业包管理")]
    public class PlatMaterialIndustryController(IPlatMaterialIndustryService PlatMaterialIndustryService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatMaterialIndustrySaveDto data)
        {
            return await PlatMaterialIndustryService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatMaterialIndustryService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatMaterialIndustryOutDto> Get(IdRequest request)
        {
            return await PlatMaterialIndustryService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatMaterialIndustryOutDto>> List(PlatMaterialIndustrySearchDto data)
        {
            return await PlatMaterialIndustryService.GetPageListAsync(data, false);
        }

        /// <summary>下拉用：全部启用的行业包（按排序号）</summary>
        [HttpPost]
        public async Task<List<PlatMaterialIndustryOutDto>> Options()
        {
            var rows = await PlatMaterialIndustryService.GetListAsync(new PlatMaterialIndustrySearchDto { All = true }, false);
            return rows.Where(x => x.IsEnabled).OrderBy(x => x.OrderNo).ThenBy(x => x.Code).ToList();
        }

        [HttpPost]
        public async Task<bool> Upd(PlatMaterialIndustrySaveDto data)
        {
            return await PlatMaterialIndustryService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatMaterialIndustrySaveDto> data)
        {
            return await PlatMaterialIndustryService.UpdsAsync(data.Datas);
        }
    }
}
