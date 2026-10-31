namespace BaseCore.Base.Application
{

    /// <summary>
    /// 租户信息
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "租户信息", Description = "租户信息")]
    public class SysTenantController(ISysTenantService SysTenantService) : IBaseTController<SysTenantSaveDto, SysTenantOutDto, SysTenantSearchDto>
	{

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysTenantService.DelByIdsAsync(ids);
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysTenantSaveDto data)
        {
            return await SysTenantService.AddAsync(data);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<SysTenantOutDto> Get(decimal id)
		{
			return await SysTenantService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		[AllowAnonymous] // 允许匿名访问
        public async Task<PagedRes<SysTenantOutDto>> List(SysTenantSearchDto data)
		{
			return await SysTenantService.GetPageListAsync(data, false);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysTenantSaveDto data)
		{
			return await SysTenantService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysTenantSaveDto> data)
		{
			return await SysTenantService.UpdsAsync(data);
		}
	}

}
