namespace BaseCore.Base.Application
{

	/// <summary>
	/// 用户权限服务
	/// </summary>
	[ApiDescriptionSettings("系统服务")]
	public class SysUserPermissionController : IBaseMstTController<SysUserPermissionListSaveDto<SysUserPermissionSaveDto>, SysUserPermissionSaveDto, SysUserPermissionOutDto, SysUserPermissionSearchDto>
	{
		private readonly ISysUserPermissionService SysUserPermissionService;

		public SysUserPermissionController(ISysUserPermissionService SysUserPermissionService)
		{
			this.SysUserPermissionService = SysUserPermissionService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysUserPermissionSaveDto data)
        {
            return await SysUserPermissionService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysUserPermissionService.DelByMstId(mstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<List<SysUserPermissionOutDto>> GetByMstId(decimal mstId)
		{
			return await SysUserPermissionService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysUserPermissionListSaveDto<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysUserPermissionListSaveDto<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysUserPermissionService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysUserPermissionOutDto> Get(decimal id)
		{
			return await SysUserPermissionService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysUserPermissionOutDto>> List(SysUserPermissionSearchDto data)
		{
			return await SysUserPermissionService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysUserPermissionSaveDto data)
		{
			return await SysUserPermissionService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.UpdsAsync(data);
		}

	}

}
