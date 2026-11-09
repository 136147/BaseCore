namespace BaseCore.Biz.Application.Controller
{

    /// <summary>
    /// 用户-菜单配置项服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "用户-菜单配置项服务", Description = "用户-菜单配置项服务", IgnoreApi = true)]
    public class SysMenuConfigUserController : IBaseMstTController<SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto>, SysMenuConfigUserSaveDto, SysMenuConfigUserOutDto, SysMenuConfigUserSearchDto>
	{
		private readonly ISysMenuConfigUserService SysMenuConfigUserService;

		public SysMenuConfigUserController(ISysMenuConfigUserService SysMenuConfigUserService)
		{
			this.SysMenuConfigUserService = SysMenuConfigUserService;
		}

		/// <summary>
		/// 删除某个MstId下的数据
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysMenuConfigUserService.DelByMstId(request.MstId);
		}

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(SysMenuConfigUserSaveDto data)
        {
            return await SysMenuConfigUserService.AddAsync(data);
        }

        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysMenuConfigUserOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysMenuConfigUserService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
		{
			return await SysMenuConfigUserService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
		{
			return await SysMenuConfigUserService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysMenuConfigUserService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysMenuConfigUserOutDto> Get(IdRequest request)
		{
			return await SysMenuConfigUserService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysMenuConfigUserOutDto>> List(SysMenuConfigUserSearchDto data)
		{
			return await SysMenuConfigUserService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysMenuConfigUserSaveDto data)
		{
			return await SysMenuConfigUserService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysMenuConfigUserSaveDto> data)
		{
			return await SysMenuConfigUserService.UpdsAsync(data.Datas);
		}

	}



}
