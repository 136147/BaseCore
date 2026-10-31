namespace BaseCore.Base.Application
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
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<bool> DelByMstId(decimal mstId)
		{
			return await SysMenuService.DelByMstId(mstId);
		}


        /// <summary>
        /// 获取某个MstId下的数据列表
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<List<SysMenuOutDto>> GetByMstId(decimal mstId)
		{
			return await SysMenuService.GetByMstId(mstId);
		}

		/// <summary>
		/// 保存列表，包括新增删除修改
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> SaveMst(SysMenuListSaveDto<SysMenuSaveDto> data)
		{
			return await SysMenuService.SaveMst(data);
		}

		/// <summary>
		/// 新增列表
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> AddMst(SysMenuListSaveDto<SysMenuSaveDto> data)
		{
			return await SysMenuService.AddMst(data);
		}

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysMenuService.DelByIdsAsync(ids);
		}

		/// <summary>
		/// 获取单个
		/// </summary>
		/// <param name="id"></param>
		/// <returns></returns>
		[HttpGet]
		public async Task<SysMenuOutDto> Get(decimal id)
		{
			return await SysMenuService.GetByIdAsync(id);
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
		public async Task<bool> Upds(List<SysMenuSaveDto> data)
		{
			return await SysMenuService.UpdsAsync(data);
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
        [HttpGet]
        public async Task<List<MenuFieldTypeDto>> GetAllTypes()
		{
			return await SysMenuService.GetAllTypes();

        }

		/// <summary>
		/// 获取菜单的列配置
		/// </summary>
		/// <param name="menuId"></param>
		/// <returns></returns>
        [HttpGet]
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(decimal menuId)
		{
			return await SysMenuService.GetMenuConfigItems(menuId);

        }

        /// <summary>
        /// 获取菜单的用户喜好列配置
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(decimal menuId)
		{
			return await SysMenuService.GetMenuConfigItemsByUserId(menuId);
        }

        /// <summary>
        /// 保存菜单的列配置
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
		{
			return await SysMenuService.SaveMenuConfigs(data);
		}

        /// <summary>
        /// 保存菜单的用户喜好列配置
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
		{
			return await SysMenuService.SaveUserMenuConfigs(data);
        }
    }

}
