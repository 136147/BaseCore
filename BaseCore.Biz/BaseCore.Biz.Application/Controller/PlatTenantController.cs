using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Biz.Application.Controller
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
        /// 开通租户（平台管理员直接建租户，落库后由平台审核启用）
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Add(SysTenantSaveDto data)
        {
            // 平台端开通的租户，归属列由服务层按编码补齐（TenantId = Code）
            data.TenantId = null;
            return await SysTenantService.AddAsync(data);
        }

        /// <summary>
        /// 修改租户资料
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Upd(SysTenantSaveDto data)
        {
            return await SysTenantService.UpdAsync(data);
        }

        /// <summary>
        /// 删除租户（平台自身租户由服务层拦截）
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysTenantService.DelByIdsAsync(request.Ids);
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
        /// 租户状态流转：审核通过 / 禁用 / 重新启用（可同时改有效期）
        /// </summary>
        /// <remarks>
        /// 单独一个入口，因为 <c>待审核 == 0 == default</c> 在补丁语义的 Upd 里会被当成“没传”，
        /// 导致“已禁用 → 待审核”这种明确传 0 的流转改不动。
        /// </remarks>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> SetStatus(TenantStatusDto data)
        {
            return await SysTenantService.ChangeTenantStatusAsync(data);
        }

        /// <summary>
        /// 修改租户名称（只改名，租户编码不允许修改）
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Rename(TenantRenameDto data)
        {
            return await SysTenantService.RenameAsync(data);
        }

        /// <summary>
        /// 手动初始化租户基础数据（菜单/系统配置/数据字典/导入配置 + 管理员账号）
        /// </summary>
        /// <remarks>审核通过时会自动执行一次；这个手动入口用于补数据或重建被删乱的基础数据（幂等，只补缺）。</remarks>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> InitBaseData(IdRequest request)
        {
            return await SysTenantService.InitializeBaseDataAsync(request.Id);
        }

        /// <summary>
        /// 获取单个租户详情
        /// </summary>
        [HttpPost]
        public async Task<SysTenantOutDto> Get(IdRequest request)
        {
            return await SysTenantService.GetByIdAsync(request.Id);
        }
    }
}
