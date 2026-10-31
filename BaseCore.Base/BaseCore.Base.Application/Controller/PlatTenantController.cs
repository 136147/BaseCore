using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 平台租户管理（平台管理员视角）
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台租户管理", Description = "平台管理员管理租户")]
    public class PlatTenantController(ISysTenantService SysTenantService) : IDynamicApiController
    {
        /// <summary>
        /// 获取所有租户列表（不过滤租户）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysTenantOutDto>> List(SysTenantSearchDto data)
        {
            return await SysTenantService.GetPageListAsync(data, false);
        }

        /// <summary>
        /// 审核租户
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Audit(SysTenantSaveDto data)
        {
            return await SysTenantService.UpdAsync(data);
        }

        /// <summary>
        /// 获取单个租户详情
        /// </summary>
        [HttpGet]
        public async Task<SysTenantOutDto> Get(decimal id)
        {
            return await SysTenantService.GetByIdAsync(id);
        }
    }
}
