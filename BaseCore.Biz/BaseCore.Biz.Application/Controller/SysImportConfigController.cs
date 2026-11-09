namespace BaseCore.Biz.Application.Controller
{
	/// <summary>
	/// 导入配置服务
	/// </summary>
	[ApiDescriptionSettings("系统服务", Tag = "导入配置", Description = "导入配置")]
    public class SysImportConfigController : IBaseMstTController<SysImportConfigListSaveDto<SysImportConfigSaveDto>, SysImportConfigSaveDto, SysImportConfigOutDto, SysImportConfigSearchDto>
	{
		private readonly ISysImportConfigService SysImportConfigService;

		public SysImportConfigController(ISysImportConfigService SysImportConfigService)
		{
			this.SysImportConfigService = SysImportConfigService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysImportConfigSaveDto data)
        {
            return await SysImportConfigService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysImportConfigService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysImportConfigOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysImportConfigService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysImportConfigListSaveDto<SysImportConfigSaveDto> data)
		{
			return await SysImportConfigService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysImportConfigListSaveDto<SysImportConfigSaveDto> data)
		{
			return await SysImportConfigService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysImportConfigService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysImportConfigOutDto> Get(IdRequest request)
		{
			return await SysImportConfigService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysImportConfigOutDto>> List(SysImportConfigSearchDto data)
		{
			return await SysImportConfigService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysImportConfigSaveDto data)
		{
			return await SysImportConfigService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysImportConfigSaveDto> data)
		{
			return await SysImportConfigService.UpdsAsync(data.Datas);
		}

	}



}
