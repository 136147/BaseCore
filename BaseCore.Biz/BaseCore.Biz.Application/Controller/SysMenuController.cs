namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 菜单信息
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "菜单信息", Description = "菜单信息")]
    public class SysMenuController(ISysMenuService SysMenuService) : IBaseMstTController<SysMenuListSaveDto<SysMenuSaveDto>, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>
	{
        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(SysMenuSaveDto data)
        {
            return await SysMenuService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<bool> DelByMstId(MstIdRequest request)
		{
			return await SysMenuService.DelByMstId(request.MstId);
		}


        /// <summary>
        /// 获取当前登录用户可见的系统导航树（后台界面左侧导航）
        /// </summary>
        /// <remarks>
        /// 租户超管返回全部菜单，普通用户按 Token 里的 MenuIds 过滤并补齐祖先节点。
        /// 动作名不带 Get/List/Add/Upd/Del 前缀，因此不受权限码约定约束（登录即可访问）。
        /// </remarks>
        [HttpPost]
        public async Task<List<MenuTreeOut>> MyMenus()
        {
            return await SysMenuService.GetMyMenusAsync();
        }


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
		public async Task<List<SysMenuOutDto>> GetByMstId(MstIdRequest request)
		{
			return await SysMenuService.GetByMstId(request.MstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysMenuListSaveDto<SysMenuSaveDto> data)
		{
			return await SysMenuService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysMenuListSaveDto<SysMenuSaveDto> data)
		{
			return await SysMenuService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(IdsRequest request)
		{
			return await SysMenuService.DelByIdsAsync(request.Ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
		[HttpPost]
		public async Task<SysMenuOutDto> Get(IdRequest request)
		{
			return await SysMenuService.GetByIdAsync(request.Id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysMenuOutDto>> List(SysMenuSearchDto data)
		{
			return await SysMenuService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysMenuSaveDto data)
		{
			return await SysMenuService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(UpdsRequest<SysMenuSaveDto> data)
		{
			return await SysMenuService.UpdsAsync(data.Datas);
		}

        /// <summary>
        /// 根据JSON转换成对象
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<JsonMenuRepDto> JsonToObj(JsonMenuReqDto data)
		{
			return await SysMenuService.JsonToObj(data);
        }

        /// <summary>
        /// 获取自定义类型列表
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<MenuFieldTypeDto>> GetAllTypes()
		{
			return await SysMenuService.GetAllTypes();

        }

		/// <summary>
		/// 获取菜单的列配置
		/// </summary>
		/// <param name="request">request body</param>
		/// <returns></returns>
        [HttpPost]
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(MenuIdRequest request)
		{
			return await SysMenuService.GetMenuConfigItems(request.MenuId);

        }

        /// <summary>
        /// 获取菜单的用户喜好列配置
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(MenuIdRequest request)
		{
			return await SysMenuService.GetMenuConfigItemsByUserId(request.MenuId);
        }

        /// <summary>
        /// 保存菜单的列配置
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
		{
			return await SysMenuService.SaveMenuConfigs(data);
		}

        /// <summary>
        /// 保存菜单的用户喜好列配置
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
		{
			return await SysMenuService.SaveUserMenuConfigs(data);
        }

        /// <summary>
        /// 启用/停用菜单（停用连带整棵子树失效）
        /// </summary>
        /// <remarks>
        /// 权限码 <c>sys_menu:setstatus</c>（独立按钮动作）在 <c>JwtHandler.CustomActionPermissions</c> 里显式登记；
        /// 状态变更会发 <c>sys_menu:setstatus</c> 动作消息，消息模板绑上它即可监听菜单启停。
        /// </remarks>
        [HttpPost]
        public async Task<bool> SetStatus(SysMenuSetStatusRequest data)
        {
            return await SysMenuService.SetStatusAsync(data.Id, data.Enabled);
        }
    }

}
