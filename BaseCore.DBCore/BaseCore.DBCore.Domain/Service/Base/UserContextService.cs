
using Furion.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 用户信息服务-可用于没有授权的时候，添加用户和租户信息
    /// </summary>
    public class UserContextService : IScoped
    {

        public decimal UserId { get; set; }

        public string TenantId { get; set; }

        public DeviceTypeEnum DeviceType { get; set; }

        /// <summary>
        /// 是否启用了事务
        /// </summary>
        public bool IsTran { get; protected set; } = false;

        public UserContextService()
        {
            // 默认取Token的
            UserId = HttpContextHelper.UserId;
            TenantId = HttpContextHelper.TenantId;
            DeviceType = HttpContextHelper.DeviceType;
        }

        public void InitData(decimal userId, string tenantId, DeviceTypeEnum deviceType)
        {
            UserId = userId;
            TenantId = tenantId;
            DeviceType = deviceType;
        }

        /// <summary>
        /// 设置事务状态-避免冲突
        /// </summary>
        /// <param name="isTran"></param>
        public void SetTran(bool isTran)
        {
            IsTran = isTran;

        }
    }
}
