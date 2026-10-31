namespace BaseCore.Base.Application
{

    /// <summary>
    /// 菜单配置项服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "菜单配置项服务", Description = "菜单配置项服务", IgnoreApi = true)]
    public class SysMenuConfigController : IBaseMstTController<SysMenuConfigListSaveDto<SysMenuConfigSaveDto>, SysMenuConfigSaveDto, SysMenuConfigOutDto, SysMenuConfigSearchDto>
	{
		private readonly ISysMenuConfigService SysMenuConfigService;

		public SysMenuConfigController(ISysMenuConfigService SysMenuConfigService)
		{
			this.SysMenuConfigService = SysMenuConfigService;
		}

        /// <summary>
        /// 新增单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(SysMenuConfigSaveDto data)
        {
            return await SysMenuConfigService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysMenuConfigService.DelByMstId(mstId);
		}


		/// <summary>
		/// 获取某个MstId下的数据列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<List<SysMenuConfigOutDto>> GetByMstId(decimal mstId)
		{
			return await SysMenuConfigService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
		{
			return await SysMenuConfigService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
		{
			return await SysMenuConfigService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysMenuConfigService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysMenuConfigOutDto> Get(decimal id)
		{
			return await SysMenuConfigService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysMenuConfigOutDto>> List(SysMenuConfigSearchDto data)
		{
			return await SysMenuConfigService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysMenuConfigSaveDto data)
		{
			return await SysMenuConfigService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysMenuConfigSaveDto> data)
		{
			return await SysMenuConfigService.UpdsAsync(data);
		}

	}



}
