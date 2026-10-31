using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysTenant服务
    /// </summary>
    public class SysTenantService : BaseServiceT<SysTenant, SysTenantSaveDto, SysTenantOutDto, SysTenantSearchDto>, ISysTenantService
    {
        public SysTenantService()
        {

        }

        /// <summary>
        /// 获取启用租户信息
        /// </summary>
        /// <param name="tenantId"></param>
        /// <returns></returns>
        public async Task<SysTenantOutDto> GetByTenantId(string? tenantId)
        {
            var result = await Db.Queryable<SysTenant>()
                .NotDel()
                .Where(x => x.TenantId == tenantId)
                .Select(x => new SysTenantOutDto
                {
                    Id = x.Id.SelectAll(),
                })
                .FirstAsync();
            return result;
        }

    }

    public interface ISysTenantService : IBaseServiceT<SysTenant, SysTenantSaveDto, SysTenantOutDto, SysTenantSearchDto>
    {
        /// <summary>
        /// 获取启用租户信息
        /// </summary>
        /// <param name="tenantId"></param>
        /// <returns></returns>
        Task<SysTenantOutDto> GetByTenantId(string? tenantId);

    }
}
