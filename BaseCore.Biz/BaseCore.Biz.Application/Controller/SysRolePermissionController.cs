namespace BaseCore.Biz.Application.Controller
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
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysRolePermissionService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysRolePermissionOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysRolePermissionService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.SaveMst(data);
		}

		/// <summary>
		/// 角色授权弹窗数据：全量租户菜单树（含按钮）+ 该角色已勾选的菜单
		/// </summary>
		/// <remarks>
		/// 动作名不在 JwtHandler 的权限码映射表里（不是 Get/List/Add/Upd/Del 系列），
		/// 接口级校验只要求登录；真正的身份校验（平台管理员/租户管理员）
		/// 在 SysRolePermissionService.EnsureCanAuthorizeAsync 里。
		/// </remarks>
		/// <param name="request">request body，id 为角色主键</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<RoleAuthorizeOut> AuthorizeMenus(IdRequest request)
		{
			return await SysRolePermissionService.GetRoleAuthorizeAsync(request.Id);
		}

		/// <summary>
		/// 保存角色授权（全量覆盖：传入的菜单主键就是保存后该角色的全部授权）
		/// </summary>
		/// <param name="data">角色主键 + 勾选的菜单主键</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveAuthorizeMenus(RoleAuthorizeSaveDto data)
		{
			return await SysRolePermissionService.SaveRoleAuthorizeAsync(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysRolePermissionService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysRolePermissionOutDto> Get(IdRequest request)
		{
			return await SysRolePermissionService.GetByIdAsync(request.Id);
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
		public async Task<bool> Upds(UpdsRequest<SysRolePermissionSaveDto> data)
		{
			return await SysRolePermissionService.UpdsAsync(data.Datas);
		}

	}

}
