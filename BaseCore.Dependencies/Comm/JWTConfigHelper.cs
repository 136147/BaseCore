using System;
using System.Collections.Generic;
using System.Text;
using Furion;

namespace BaseCore
{
    /// <summary>
    /// JWT配置文件获取值
    /// </summary>
    public static class JWTConfigHelper
    {
        /// <summary>
        /// JWT-Token过期时间（分钟，缺失时回落到 Furion 默认值 20，避免取到 0 导致续期签发的 token 立即过期）
        /// </summary>
        public static int ExpiredTime
        {
            get
            {
                var value = ConfigAccessor.Get<int?>("JWTSettings:ExpiredTime");
                return value is > 0 ? value.Value : 20;
            }
        }

        /// <summary>
        /// JWT-RefreshToken过期天数（缺失时回落到默认 7 天）
        /// </summary>
        public static int RfExpiredDay
        {
            get
            {
                var value = ConfigAccessor.Get<int?>("JWTSettings:RfExpiredDay");
                return value is > 0 ? value.Value : 7;
            }
        }

        /// <summary>
        /// JWT-Redis过期时间-分钟
        /// </summary>
        public static int RedisExpiredTime => RfExpiredDay * 24 * 60;
    }
}
