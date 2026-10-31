
using Furion;
using Furion.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Redis
{
    /// <summary>
    /// 验证码服务类，提供验证码相关的业务逻辑处理方法
    /// </summary>
    public class CaptchaService : RedisService
    {
        public CaptchaService() : base(AppSettingsConfigHelper.CaptchaDb)
        {
        }
    }
}
