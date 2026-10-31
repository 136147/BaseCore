namespace BaseCore.Base.Application
{

	/// <summary>
	/// 角色权限服务
	/// </summary>
	[ApiDescriptionSettings("系统服务")]
	public class SysRolePermissionController : IBaseMstTController<SysRolePermissionListSaveDto<SysRolePermissionSaveDto>, SysRolePermissionSaveDto, SysRolePermissionOutDto, SysRolePermissionSearchDto>
	{
		private readonly ISysRolePermissionService SysRolePermissionService;

		public SysRolePermissionController(ISysRolePermissionService SysRolePermissionService)
		{
			this.SysRolePermissionService = SysRolePermissionService;
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysRolePermissionSaveDto data)
        {
            return await SysRolePermissionService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysRolePermissionService.DelByMstId(mstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<List<SysRolePermissionOutDto>> GetByMstId(decimal mstId)
		{
			return await SysRolePermissionService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysRolePermissionService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysRolePermissionOutDto> Get(decimal id)
		{
			return await SysRolePermissionService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysRolePermissionOutDto>> List(SysRolePermissionSearchDto data)
		{
			return await SysRolePermissionService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysRolePermissionSaveDto data)
		{
			return await SysRolePermissionService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.UpdsAsync(data);
		}

	}

}
