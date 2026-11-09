namespace BaseCore.Biz.Application.Controller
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
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysUserPermissionService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysUserPermissionOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysUserPermissionService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysUserPermissionListSaveDto<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysUserPermissionListSaveDto<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysUserPermissionService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysUserPermissionOutDto> Get(IdRequest request)
		{
			return await SysUserPermissionService.GetByIdAsync(request.Id);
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
		public async Task<bool> Upds(UpdsRequest<SysUserPermissionSaveDto> data)
		{
			return await SysUserPermissionService.UpdsAsync(data.Datas);
		}

	}

}
