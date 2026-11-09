namespace BaseCore.Biz.Application.Controller
{

	/// <summary>
	/// 数据字典类型服务
	/// </summary>
	[ApiDescriptionSettings("系统服务", Tag = "数据字典类型", Description = "数据字典类型")]
    public class SysParamTypeController : IBaseMstTController<SysParamTypeListSaveDto<SysParamTypeSaveDto>, SysParamTypeSaveDto, SysParamTypeOutDto, SysParamTypeSearchDto>
	{
		private readonly ISysParamTypeService SysParamTypeService;

		public SysParamTypeController(ISysParamTypeService SysParamTypeService)
		{
			this.SysParamTypeService = SysParamTypeService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysParamTypeSaveDto data)
        {
            return await SysParamTypeService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysParamTypeService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysParamTypeOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysParamTypeService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysParamTypeListSaveDto<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysParamTypeListSaveDto<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysParamTypeService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysParamTypeOutDto> Get(IdRequest request)
		{
			return await SysParamTypeService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysParamTypeOutDto>> List(SysParamTypeSearchDto data)
		{
			return await SysParamTypeService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysParamTypeSaveDto data)
		{
			return await SysParamTypeService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.UpdsAsync(data.Datas);
		}

	}



}
