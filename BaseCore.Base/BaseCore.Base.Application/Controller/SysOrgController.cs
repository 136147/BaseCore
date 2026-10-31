namespace BaseCore.Base.Application
{

    /// <summary>
    /// 组织信息服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "组织信息服务", Description = "组织信息服务")]
    public class SysOrgController : IBaseMstTController<SysOrgListSaveDto<SysOrgSaveDto>, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>
	{
		private readonly ISysOrgService SysOrgService;

		public SysOrgController(ISysOrgService SysOrgService)
		{
			this.SysOrgService = SysOrgService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysOrgSaveDto data)
        {
            return await SysOrgService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysOrgService.DelByMstId(mstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<List<SysOrgOutDto>> GetByMstId(decimal mstId)
		{
			return await SysOrgService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysOrgListSaveDto<SysOrgSaveDto> data)
		{
			return await SysOrgService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysOrgListSaveDto<SysOrgSaveDto> data)
		{
			return await SysOrgService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysOrgService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysOrgOutDto> Get(decimal id)
		{
			return await SysOrgService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysOrgOutDto>> List(SysOrgSearchDto data)
		{
			return await SysOrgService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysOrgSaveDto data)
		{
			return await SysOrgService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysOrgSaveDto> data)
		{
			return await SysOrgService.UpdsAsync(data);
		}

	}

}
