namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台配置管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台配置", Description = "平台级系统配置管理")]
    public class PlatConfigController(IPlatConfigService PlatConfigService) : IDynamicApiController
    {
        [HttpPost]
        public async Task<bool> Add(PlatConfigSaveDto data)
        {
            return await PlatConfigService.AddAsync(data);
        }

        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await PlatConfigService.DelByIdsAsync(request.Ids);
        }

        [HttpPost]
        public async Task<PlatConfigOutDto> Get(IdRequest request)
        {
            return await PlatConfigService.GetByIdAsync(request.Id);
        }

        [HttpPost]
        public async Task<PagedRes<PlatConfigOutDto>> List(PlatConfigSearchDto data)
        {
            return await PlatConfigService.GetPageListAsync(data, false);
        }

        [HttpPost]
        public async Task<bool> Upd(PlatConfigSaveDto data)
        {
            return await PlatConfigService.UpdAsync(data);
        }

        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<PlatConfigSaveDto> data)
        {
            return await PlatConfigService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 根据编码获取配置值
        /// </summary>
        [HttpPost]
        public async Task<string?> GetValue(CodeRequest request)
        {
            return await PlatConfigService.GetValueByCode(request.Code);
        }
    }
}
