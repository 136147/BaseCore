namespace BaseCore.Base.Application.Controller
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
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await PlatConfigService.DelByIdsAsync(ids);
        }

        [HttpGet]
        public async Task<PlatConfigOutDto> Get(decimal id)
        {
            return await PlatConfigService.GetByIdAsync(id);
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
        public async Task<bool> Upds(List<PlatConfigSaveDto> data)
        {
            return await PlatConfigService.UpdsAsync(data);
        }

        /// <summary>
        /// 根据编码获取配置值
        /// </summary>
        [HttpGet]
        public async Task<string?> GetValue(string code)
        {
            return await PlatConfigService.GetValueByCode(code);
        }
    }
}
