namespace BaseCore.Biz.Application.Controller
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
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysTenantService.DelByIdsAsync(request.Ids);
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
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<SysTenantOutDto> Get(IdRequest request)
		{
			return await SysTenantService.GetByIdAsync(request.Id);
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
		public async Task<bool> Upds(UpdsRequest<SysTenantSaveDto> data)
		{
			return await SysTenantService.UpdsAsync(data.Datas);
		}
	}

}
