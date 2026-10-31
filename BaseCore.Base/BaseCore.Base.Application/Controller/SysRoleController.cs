
namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 角色信息
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "角色信息", Description = "角色信息")]
    public class SysRoleController(ISysRoleService SysRoleService) : IBaseTController<SysRoleSaveDto, SysRoleOutDto, SysRoleSearchDto>
	{

		/// <summary>
		/// 删除批量
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Dels(List<decimal> ids)
		{
			return await SysRoleService.DelByIdsAsync(ids);
		}

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysRoleSaveDto data)
        {
            return await SysRoleService.AddAsync(data);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
		public async Task<SysRoleOutDto> Get(decimal id)
		{
			return await SysRoleService.GetByIdAsync(id);
		}

		/// <summary>
		/// 分页数据
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<PagedRes<SysRoleOutDto>> List(SysRoleSearchDto data)
		{
			return await SysRoleService.GetPageListAsync(data);
		}

		/// <summary>
		/// 修改单个
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upd(SysRoleSaveDto data)
		{
			return await SysRoleService.UpdAsync(data);
		}

		/// <summary>
		/// 修改批量
		/// </summary>
		/// <param name="data"></param>
		/// <returns></returns>
		[HttpPost]
		public async Task<bool> Upds(List<SysRoleSaveDto> data)
		{
			return await SysRoleService.UpdsAsync(data);
		}
	}




}
