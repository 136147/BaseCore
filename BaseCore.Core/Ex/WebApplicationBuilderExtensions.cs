using AspNetCoreRateLimit;
using AspNetCoreRateLimit.Redis;
using BaseCore.Core.Middle;
using BaseCore.Core.Provider;
using BaseCore.DBCore.Method;
using Furion.JsonSerialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace BaseCore.Core.Ex
{
    /// <summary>
    /// Builder扩展类
    /// </summary>
    public static class WebApplicationBuilderExtensions
    {

        /// <summary>
        /// 自定义初始化
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static WebApplicationBuilder AddCustomInit(this WebApplicationBuilder builder)
        {
            // JWT 配置（JWTSettings）按约定独立放在 jwt.json 中，但 Furion/ASP.NET Core 都不会自动加载它。
            // 必须在这里显式加入配置管道，否则 JWTSettings 缺失时：
            //   1) Furion 回落到内置默认签名密钥（公开常量，任何人都能拿它伪造 token）；
            //   2) JWTConfigHelper.ExpiredTime / RedisExpiredTime 全部取到 0，自动续期签发出的 token 立即过期。
            AddJwtSettingsFile(builder);

            // 配置转发的头部选项
            var forwardedConfig = builder.Configuration;
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                // 告诉中间件要处理 X-Forwarded-For 和 X-Forwarded-Proto 头
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

                // 安全约束：默认只信任回环地址（框架默认行为）。
                // 反向代理部署时必须在 appsettings 的 Security:KnownProxies / Security:KnownNetworks 中显式声明可信代理，
                // 严禁清空这两个集合——清空等于信任任意来源的 X-Forwarded-For，攻击者可伪造 IP 绕过登录限流、
                // 在线互踢与 IP 一致性校验（AuthService.Validate 会比对请求 IP）。
                var knownProxies = forwardedConfig.GetSection("Security:KnownProxies").Get<string[]>();
                var knownNetworks = forwardedConfig.GetSection("Security:KnownNetworks").Get<string[]>();

                if (knownProxies is { Length: > 0 } || knownNetworks is { Length: > 0 })
                {
                    options.KnownProxies.Clear();
                    options.KnownIPNetworks.Clear();

                    foreach (var proxy in knownProxies ?? [])
                    {
                        if (IPAddress.TryParse(proxy, out var proxyAddress))
                        {
                            options.KnownProxies.Add(proxyAddress);
                        }
                    }

                    foreach (var network in knownNetworks ?? [])
                    {
                        if (System.Net.IPNetwork.TryParse(network, out var ipNetwork))
                        {
                            options.KnownIPNetworks.Add(ipNetwork);
                        }
                    }
                }
            });

            builder.Inject();

            builder.AddRedis();

            builder.AddIpRateLimit();

            builder.Services.AddCorsAccessor();

            builder.Services.AddHttpContextAccessor();

            // 2. 如果你用的是 ASP.NET Core Web API，还需要配置系统默认的 JSON 序列化
            builder.Services.ConfigureHttpJsonOptions(options =>
            {
                options.SerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
            });

            builder.Services.AddJwt<JwtHandler>(enableGlobalAuthorize: true, jwtBearerConfigure : options =>
            {
                // 保留你现有的配置（如 TokenValidationParameters 等）
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = context =>
                    {
                        // 禁止默认的挑战处理（包括设置 StatusCode 和写入响应）
                        // 注意：HandleResponse() 会跳过 JwtBearer 默认的 401 状态码设置，
                        // 因此必须在此处显式写回 401，否则未认证请求会以 200 空响应返回。
                        context.HandleResponse();

                        if (context.Response.HasStarted)
                        {
                            return Task.CompletedTask;
                        }

                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/json";

                        var res = JSON.Serialize(new JsonResult(CustomUnifyResultProvider.ApiResponse(context.Response.StatusCode, errors: "未认证或登录已失效，请重新登录")
                                , null));

                        return context.Response.WriteAsync(res);
                    },
                    OnForbidden = context =>
                    {
                        Task resTask = Task.CompletedTask;
                        if (!context.Response.HasStarted)
                        {
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            context.Response.ContentType = "application/json";

                            var res = JSON.Serialize(new JsonResult(CustomUnifyResultProvider.ApiResponse(context.Response.StatusCode, errors: "禁止访问")
                                    , null));
                            resTask = context.Response.WriteAsync(res);
                        }

                        return resTask;
                    }
                };
            }); // JWT授权

            builder.Services.AddControllers(options =>
            {
                // 添加过滤器

            });

            // ✅ 动态API控制器（在JWT和AddControllers之后）
            // builder.Services.AddDynamicApiControllers();

            builder.Services.AddInject();

            // 替换默认的统一结果提供器（这就是正确的配置方法）
            builder.Services.AddUnifyResult<CustomUnifyResultProvider>();

            builder.Services.DBAopInit();

            return builder;
        }

        /// <summary>
        /// 添加访问并发策略
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static WebApplicationBuilder AddIpRateLimit(this WebApplicationBuilder builder)
        {
            if (AppSettingsConfigHelper.IsUseIpRateLimit)
            {
                // 1. 加载限流配置
                var rateLimitConfig = builder.Configuration.GetSection("IpRateLimiting");
                builder.Services.Configure<IpRateLimitOptions>(rateLimitConfig);

                // 2. 🔑 关键：注册 IRateLimitConfiguration（必须在 Redis 限流之前）
                builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();

                // 3. 🔑 关键：注册 Redis 限流服务（替换内存存储）
                //    这个扩展方法会注册 Redis 版本的 IIpPolicyStore、IRateLimitCounterStore 和 IProcessingStrategy
                builder.Services.AddRedisRateLimiting();
            }

            return builder;
        }

        /// <summary>
        /// 添加Redis
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static WebApplicationBuilder AddRedis(this WebApplicationBuilder builder)
        {
            // 1. 获取 Redis 连接字符串
            var redisConnectionString = AppSettingsConfigHelper.RedisConnStr;

            // 2. 注册 Redis 连接（单例模式）
            builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                var configuration = ConfigurationOptions.Parse(redisConnectionString ?? string.Empty);
                configuration.AbortOnConnectFail = false;  // 连接失败时不抛异常
                configuration.ConnectTimeout = 5000;
                configuration.SyncTimeout = 5000;
                // configuration.DefaultDatabase = 0;  // 默认使用数据库0
                var conn = ConnectionMultiplexer.Connect(configuration);

                return conn;
            });

            // 3. 注册分布式缓存
            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
                //options.InstanceName = "RateLimit_";
            });

            return builder;
        }

        /// <summary>
        /// 把 jwt.json（JWTSettings 段）加入配置管道
        /// </summary>
        /// <param name="builder"></param>
        private static void AddJwtSettingsFile(WebApplicationBuilder builder)
        {
            // dotnet run 时 ContentRoot 是项目目录，发布/容器运行时是程序目录，两处都要找
            var candidates = new[]
            {
                Path.Combine(builder.Environment.ContentRootPath, "jwt.json"),
                Path.Combine(AppContext.BaseDirectory, "jwt.json"),
            };

            foreach (var file in candidates.Distinct())
            {
                if (!System.IO.File.Exists(file))
                {
                    continue;
                }

                builder.Configuration.AddJsonFile(file, optional: true, reloadOnChange: false);
                return;
            }

            // 既没有 jwt.json、appsettings 里也没有 JWTSettings 时给出显式告警，避免又静默使用 Furion 内置默认签名密钥
            if (!builder.Configuration.GetSection("JWTSettings").Exists())
            {
                Console.Error.WriteLine("[BaseCore] 告警：未找到 jwt.json，且配置中缺少 JWTSettings 段。" +
                    "JWT 将使用 Furion 内置默认签名密钥（公开值，可伪造令牌），且过期时间会回落到内置默认值。");
            }
        }
    }
}
