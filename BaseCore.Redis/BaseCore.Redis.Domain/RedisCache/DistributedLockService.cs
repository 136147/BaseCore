using Furion;
using Furion.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Redis
{
    /// <summary>
    /// 分布式锁
    /// </summary>
    public class DistributedLockService : RedisService
    {
        /// <summary>
        /// 分布式锁使用独立的 Redis 库（Redis:DlsDb，默认 3），锁 Key 与业务缓存隔离
        /// </summary>
        public DistributedLockService() : base(AppSettingsConfigHelper.DlsDb)
        {

        }

    }
}
