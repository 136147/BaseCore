namespace BaseCore.Base.Application
{
    /// <summary>
    /// 系统配置服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "系统配置服务", Description = "系统配置服务")]
    public class SysConfigController(ISysConfigService SysConfigService) : IBaseTController<SysConfigSaveDto, SysConfigOutDto, SysConfigSearchDto>
	{

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysConfigService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysConfigOutDto> Get(decimal id)
		{
			return await SysConfigService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysConfigOutDto>> List(SysConfigSearchDto data)
		{
			return await SysConfigService.GetPageListAsync(data);
		}

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(SysConfigSaveDto data)
        {
            return await SysConfigService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> Upd(SysConfigSaveDto data)
		{
			return await SysConfigService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysConfigSaveDto> data)
		{
			return await SysConfigService.UpdsAsync(data);
		}
	}

}
