namespace BaseCore.Biz.Application.Controller
{

    /// <summary>
    /// 数据字典
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "数据字典", Description = "数据字典")]
    public class SysParamController : IBaseMstTController<SysParamListSaveDto<SysParamSaveDto>, SysParamSaveDto, SysParamOutDto, SysParamSearchDto>
	{
		private readonly ISysParamService SysParamService;

		public SysParamController(ISysParamService SysParamService)
		{
			this.SysParamService = SysParamService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysParamSaveDto data)
        {
            return await SysParamService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysParamService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysParamOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysParamService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysParamListSaveDto<SysParamSaveDto> data)
		{
			return await SysParamService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysParamListSaveDto<SysParamSaveDto> data)
		{
			return await SysParamService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysParamService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysParamOutDto> Get(IdRequest request)
		{
			return await SysParamService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysParamOutDto>> List(SysParamSearchDto data)
		{
			return await SysParamService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysParamSaveDto data)
		{
			return await SysParamService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysParamSaveDto> data)
		{
			return await SysParamService.UpdsAsync(data.Datas);
		}

	}



}
