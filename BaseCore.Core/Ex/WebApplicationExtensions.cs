using AspNetCoreRateLimit;
using BaseCore.Core.Middle;
using BaseCore.DBCore.Method;

using Furion;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;

namespace BaseCore.Core.Ex
{
    /// <summary>
    /// application扩展类
    /// </summary>
    public static class WebApplicationExtensions
    {

        /// <summary>
        /// 自定义初始化
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static WebApplication AddCustomInit(this WebApplication app)
        {
            // app.UseMiddleware<ExceptionHandlingMiddleware>(); // 必须在 app.UseRouting() 之前

            // 重要：这个中间件必须在 UseAuthentication 或其他需要真实 IP 的中间件之前调用
            app.UseForwardedHeaders();

            app.UseCorsAccessor();

            // 必须在 UseAuthentication/UseAuthorization 之前：JwtHandler 依赖 GetEndpoint() 做接口级授权
            app.UseRouting();

            SnowflakeIdConfigurator.Init();

            app.UseAuthentication();
            app.UseAuthorization();

            app.UseInject();

            app.AddIpRateLimit();

            DBInit.InitDBTable();

            app.MapControllers();

            return app;
        }


        /// <summary>
        ///  启用限流
        /// </summary>
        /// <param name="app"></param>
        /// <returns></returns>
        public static WebApplication AddIpRateLimit(this WebApplication app)
        {
            if (AppSettingsConfigHelper.IsUseIpRateLimit)
            {
                app.UseIpRateLimiting();
            }
            return app;
        }
    }
}
