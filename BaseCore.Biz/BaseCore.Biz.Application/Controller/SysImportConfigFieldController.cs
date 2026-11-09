namespace BaseCore.Biz.Application.Controller
{
	/// <summary>
	/// 导入配置服务
	/// </summary>
	[ApiDescriptionSettings("系统服务", Tag = "导入配置", Description = "导入配置")]
    public class SysImportConfigFieldController : IBaseMstTController<SysImportConfigFieldListSaveDto<SysImportConfigFieldSaveDto>, SysImportConfigFieldSaveDto, SysImportConfigFieldOutDto, SysImportConfigFieldSearchDto>
	{
		private readonly ISysImportConfigFieldService SysImportConfigFieldService;

		public SysImportConfigFieldController(ISysImportConfigFieldService SysImportConfigFieldService)
		{
			this.SysImportConfigFieldService = SysImportConfigFieldService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysImportConfigFieldSaveDto data)
        {
            return await SysImportConfigFieldService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysImportConfigFieldService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysImportConfigFieldOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysImportConfigFieldService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysImportConfigFieldListSaveDto<SysImportConfigFieldSaveDto> data)
		{
			return await SysImportConfigFieldService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysImportConfigFieldListSaveDto<SysImportConfigFieldSaveDto> data)
		{
			return await SysImportConfigFieldService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysImportConfigFieldService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysImportConfigFieldOutDto> Get(IdRequest request)
		{
			return await SysImportConfigFieldService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysImportConfigFieldOutDto>> List(SysImportConfigFieldSearchDto data)
		{
			return await SysImportConfigFieldService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysImportConfigFieldSaveDto data)
		{
			return await SysImportConfigFieldService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysImportConfigFieldSaveDto> data)
		{
			return await SysImportConfigFieldService.UpdsAsync(data.Datas);
		}

	}



}
