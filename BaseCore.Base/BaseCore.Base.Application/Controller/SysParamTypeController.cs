namespace BaseCore.Base.Application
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
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysParamTypeService.DelByMstId(mstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<List<SysParamTypeOutDto>> GetByMstId(decimal mstId)
		{
			return await SysParamTypeService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysParamTypeListSaveDto<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysParamTypeListSaveDto<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysParamTypeService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysParamTypeOutDto> Get(decimal id)
		{
			return await SysParamTypeService.GetByIdAsync(id);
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
		public async Task<bool> Upds(List<SysParamTypeSaveDto> data)
		{
			return await SysParamTypeService.UpdsAsync(data);
		}

	}



}
