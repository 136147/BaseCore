namespace BaseCore.Base.Application
{
    /// <summary>
    /// 角色用户服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "角色用户服务", Description = "角色用户服务")]
    public class SysRoleUserController(ISysRoleUserService SysRoleUserService) : IBaseTController<SysRoleUserSaveDto, SysRoleUserOutDto, SysRoleUserSearchDto>
	{

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysRoleUserService.DelByIdsAsync(ids);
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysRoleUserSaveDto data)
        {
            return await SysRoleUserService.AddAsync(data);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<SysRoleUserOutDto> Get(decimal id)
		{
			return await SysRoleUserService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysRoleUserOutDto>> List(SysRoleUserSearchDto data)
		{
			return await SysRoleUserService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysRoleUserSaveDto data)
		{
			return await SysRoleUserService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysRoleUserSaveDto> data)
		{
			return await SysRoleUserService.UpdsAsync(data);
		}
	}



}
