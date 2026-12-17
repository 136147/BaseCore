using AspNetCoreRateLimit;
using BaseCore.Core.Security;
using Furion;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BaseCore.DBCore.Method;

namespace BaseCore.Core.Ex
{
    /// <summary>
    /// application扩展类
    /// </summary>
    public static class WebApplicationExtensions
    {
        /// <summary>
        /// 自定义初始化（历史入口，等价于 <see cref="UseBaseCore"/>）
        /// </summary>
        public static WebApplication AddCustomInit(this WebApplication app)
            => app.UseBaseCore();

        /// <summary>
        /// BaseCore 请求管道：转发头 → CORS → 路由 → 认证/授权 → 限流 → 建表 → 控制器
        /// </summary>
        /// <param name="app"></param>
        /// <param name="configure">代码级定制开关（不传则复用 <c>AddBaseCore</c> 注册的那份，再回退到配置）</param>
        /// <remarks>
        /// 每一段都用 <see cref="BaseCoreOptions"/> 的开关控制，消费方可只取需要的中间件：
        /// 只要 JWT（不建表）时把 <c>BaseCore:Schema:Mode</c> 设 None，或代码里 <c>o.EnableSchema = false</c>。
        /// </remarks>
        public static WebApplication UseBaseCore(this WebApplication app, Action<BaseCoreOptions>? configure = null)
        {
            var options = app.Services.GetService<BaseCoreOptions>() ?? BaseCoreOptions.FromConfiguration(app.Configuration);
            configure?.Invoke(options);

            // S2-6：把 LogSaveHelper 接到结构化日志上（幂等）。
            // 在这里而不是 AddBaseCoreLogging 里接，是因为要等容器构建完才能拿到 ILoggerFactory；
            // 放在管道最前面，后面 DBInit 建表/补种子的日志也都走结构化通道。
            if (options.EnableLogging)
            {
                Logging.BaseCoreLoggingExtensions.BindLogSink(app.Services);
            }

            // 2026-11：把 Redis 应用命名空间打到启动日志。同一台服务器上跑多个引用 BaseCore 的应用时，
            // 运维靠这一行确认「这两个应用到底隔离没隔离」——留空表示与旧版一致、共用同一套键。
            Console.WriteLine(AppKeyScope.Enabled
                ? $"[BaseCore] Redis 应用命名空间：{AppKeyScope.Prefix}（来自 AppCode={AppKeyScope.AppCode}，会话/缓存/流水号/锁/限流计数都带此前缀）"
                : "[BaseCore] Redis 应用命名空间：未配置（同一 Redis 上的多个 BaseCore 应用会共用会话/缓存/流水号/锁键；生产建议每个应用配置 AppCode）");

            // S1-5 灰度：把生效的权限码模式打到启动日志（值来自 Security:PermissionMode，每次请求实时读配置，
            // 改 appsettings.json 后热生效、不用重启）。线上漏扫到第三方动作时，临时改 Shadow 收一轮日志即可。
            if (options.EnableJwt)
            {
                var permissionMode = BaseCoreRuntime.PermissionMode;
                Console.WriteLine($"[BaseCore] 权限码模式：{permissionMode}" +
                    (BaseCoreRuntime.IsPermissionShadow
                        ? "（Shadow：未登记动作只记日志、不拦截；收齐后改为 Strict）"
                        : BaseCoreRuntime.IsPermissionStrict
                            ? "（Strict：推导不出权限码的动作按 控制器:蛇形动作 校验，未授权即 403）"
                            : "（Lenient：推导不出权限码的动作不校验，仅用于兼容旧行为）"));
            }

            // app.UseMiddleware<ExceptionHandlingMiddleware>(); // 必须在 app.UseRouting() 之前

            // 错误响应模型：选 ProblemDetails 时用标准异常管线（RFC 7807），否则仍由统一结果提供器接管。
            // 必须放在最前面，才能包住后续所有中间件里抛出的异常。
            if (BaseCoreRuntime.IsProblemDetails)
            {
                app.UseExceptionHandler();
            }

            // 重要：这个中间件必须在 UseAuthentication 或其他需要真实 IP 的中间件之前调用
            app.UseForwardedHeaders();

            app.UseCorsAccessor();

            // 必须在 UseAuthentication/UseAuthorization 之前：JwtHandler 依赖 GetEndpoint() 做接口级授权
            app.UseRouting();

            SnowflakeIdConfigurator.Init();

            if (options.EnableJwt)
            {
                app.UseAuthentication();
                app.UseAuthorization();
            }

            app.UseInject();

            if (options.EnableRateLimit)
            {
                app.AddIpRateLimit();
            }

            // 不碰库的形态（消费方自己管表结构）把 Schema:Mode 设 None 或这里关掉，等价于旧版禁 DBInit
            if (options.EnableSchema)
            {
                DBInit.InitDBTable();
            }

            app.MapControllers();

            // S1-6：对外发布公钥（匿名），下游服务自行校验令牌，不必再分发对称密钥。
            // HS256 形态下返回 {"keys":[]}（对称密钥不能发布）。
            if (options.EnableJwt)
            {
                app.MapGet(JwtKeyProvider.JwksPath, (HttpContext context) =>
                {
                    var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
                    context.Response.Headers.CacheControl = "public, max-age=300";
                    return Results.Text(JwtKeyProvider.BuildJwksJson(configuration), "application/json");
                }).AllowAnonymous();
            }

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
