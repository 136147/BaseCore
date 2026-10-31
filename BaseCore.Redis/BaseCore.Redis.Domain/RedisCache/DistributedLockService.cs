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
        private static int dbIndex = App.GetConfig<int>("Redis:DlsDb");

        public DistributedLockService() : base(AppSettingsConfigHelper.DlsDb)
        {

        }

    }
}
