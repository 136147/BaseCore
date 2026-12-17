using AspNetCoreRateLimit;
using AspNetCoreRateLimit.Redis;
using BaseCore.Core.Logging;
using BaseCore.Core.Logging.SystemLog;
using BaseCore.Core.Middle;
using BaseCore.Core.Provider;
using BaseCore.Core.Security;
using BaseCore.DBCore.Method;
using Furion.JsonSerialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyModel;
using StackExchange.Redis;
using System.Net;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace BaseCore.Core.Ex
{
    /// <summary>
    /// Builder扩展类
    /// </summary>
    /// <remarks>
    /// 装配分四层（S1-2）：
    /// <list type="number">
    /// <item><description><see cref="AddBaseCore"/>：组合壳，等价历史 <see cref="AddCustomInit"/>；</description></item>
    /// <item><description><see cref="AddBaseCoreCore"/>：配置管道、JWT 配置文件、转发头、Redis、限流、CORS、序列化；</description></item>
    /// <item><description><see cref="AddBaseCoreApi"/>：JWT 认证、控制器与三个过滤器、统一结果；</description></item>
    /// <item><description><see cref="AddBaseCoreData"/>：SqlSugar 连接、AOP、事务（<c>DBAopInit</c>）。</description></item>
    /// </list>
    /// 只要鉴权、不要数据表的消费方可以只调 Core + Api，并把 <c>BaseCore:Schema:Mode</c> 设为 <c>None</c>。
    /// </remarks>
    public static class WebApplicationBuilderExtensions
    {
        /// <summary>
        /// 手写 401/403 响应时使用的序列化选项。
        /// </summary>
        /// <remarks>
        /// 必须显式指定 <see cref="JavaScriptEncoder.Create(UnicodeRanges.All)"/>：默认的
        /// <c>JavaScriptEncoder.Default</c> 会把所有非 ASCII 字符（含中文）转义成 <c>\uXXXX</c>，
        /// 前端提示框里看到的就不是“令牌无效，请登录后访问”而是一串转义码。
        /// </remarks>
        private static readonly System.Text.Json.JsonSerializerOptions ManualJsonOptions =
            new(System.Text.Json.JsonSerializerDefaults.Web)
            {
                Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
            };

        /// <summary>
        /// 聚合包内需要被 Furion 扫描的模块程序集名。
        /// </summary>
        /// <remarks>
        /// Furion 的扫描清单是按 <c>DependencyContext.RuntimeLibraries</c> 的“库名”加载程序集的
        /// （见 Furion/App/App.cs 的 GetAssemblies：Reflect.GetAssembly(u.Name)），
        /// 一个包如果装了多个程序集，只有与包同名的那个程序集会被扫到，
        /// 其余模块（控制器所在的 *.Application、服务所在的 *.Domain）会整体漏掉
        /// （表现为接口全部 404、服务解析失败）。
        /// 这里把包内模块程序集显式加进 AppSettings:ExternalAssemblies，Furion 会把它们并入扫描清单。
        /// 源码项目引用方式（本仓库宿主）下这些程序集本来就是 project 类型，已在校验清单里，重复项会被跳过。
        /// </remarks>
        private static readonly string[] PackageModuleAssemblies =
        {
            "BaseCore.Base.Application",
            "BaseCore.Base.Domain",
            "BaseCore.Base.Model",
            "BaseCore.Base.ViewModel",
            "BaseCore.Biz.Application",
            "BaseCore.Biz.Domain",
            "BaseCore.Core",
            "BaseCore.DBCore.Domain",
            "BaseCore.DBCore.Model",
            "BaseCore.DBCore.ViewModel",
            "BaseCore.Dependencies",
            "BaseCore.File.Application",
            "BaseCore.File.Domain",
            "BaseCore.File.Model",
            "BaseCore.File.ViewModel",
            "BaseCore.Messaging.Application",
            "BaseCore.Messaging.Domain",
            "BaseCore.Redis.Domain",
            "BaseCore.Redis.Model",
            "BaseCore.Redis.ViewModel"
        };

        /// <summary>
        /// 把聚合包内的模块程序集并入 Furion 的扫描清单（必须在 Furion 初始化 App 静态类之前执行）。
        /// </summary>
        private static void AddPackageAssembliesToScan(WebApplicationBuilder builder, IEnumerable<string>? assemblyNames = null)
        {
            PruneBrokenPackagePrefixes(builder);

            var candidates = assemblyNames?.ToArray() is { Length: > 0 } custom ? custom : PackageModuleAssemblies;
            var settings = new Dictionary<string, string?>();
            var index = 0;

            foreach (var assemblyName in candidates)
            {
                try
                {
                    // 未随包分发的程序集（例如下游只引用了部分模块）直接跳过
                    var assembly = Assembly.Load(new AssemblyName(assemblyName));
                    if (string.IsNullOrWhiteSpace(assembly.Location)) continue;

                    settings[$"AppSettings:ExternalAssemblies:{index++}"] = assembly.Location;
                }
                catch (Exception)
                {
                    // 找不到就跳过：源码引用方式下本来就无需额外扫描
                }
            }

            if (settings.Count > 0) builder.Configuration.AddInMemoryCollection(settings);
        }

        /// <summary>
        /// 摘掉「包名而不是程序集名」的扫描前缀。
        /// </summary>
        /// <remarks>
        /// 聚合包 <c>BaseCore</c> 的包名与任何程序集都不同名（宿主 BaseCore.dll 刻意不随包分发），
        /// 而 Furion 是按 <c>DependencyContext.RuntimeLibraries</c> 的库名去做 <c>Reflect.GetAssembly(库名)</c> 的
        /// （Furion/App/App.cs 的 GetAssemblies）。使用方若照抄模板把
        /// <c>AppSettings:SupportPackageNamePrefixs</c> 写成 <c>["BaseCore"]</c>，
        /// 就会在 <c>App</c> 静态构造里抛 FileNotFoundException（表现为 TypeInitializationException），
        /// 下游一启动就崩、报错信息还只指向 Furion 内部。
        /// 模块程序集本来就由上面的 <see cref="PackageModuleAssemblies"/> 注入 ExternalAssemblies，
        /// 不依赖这个前缀，所以这里把注定抛异常的前缀换成不会命中任何库的哨兵值。
        /// </remarks>
        private static void PruneBrokenPackagePrefixes(WebApplicationBuilder builder)
        {
            const string settingPath = "AppSettings:SupportPackageNamePrefixs";

            var section = builder.Configuration.GetSection(settingPath);
            if (!section.Exists()) return;

            var prefixes = section.Get<string[]>();
            if (prefixes is null || prefixes.Length == 0) return;

            var dependencyContext = DependencyContext.Default;
            if (dependencyContext is null) return;

            var kept = new List<string>();
            var dropped = new List<string>();

            foreach (var prefix in prefixes)
            {
                if (string.IsNullOrWhiteSpace(prefix)) continue;

                // 能加载成程序集（Furion / SqlSugar 这类）就保持原样；
                // 压根没有同名包库的前缀也无害（匹配不到任何库），同样保留。
                var isPackageLibrary = dependencyContext.RuntimeLibraries
                    .Any(u => string.Equals(u.Name, prefix, StringComparison.OrdinalIgnoreCase));

                if (!isPackageLibrary || CanLoadAsAssembly(prefix))
                {
                    kept.Add(prefix);
                    continue;
                }

                dropped.Add(prefix);
            }

            if (dropped.Count == 0) return;

            // IConfiguration 无法删除数组项，只能按索引覆盖：多出来的槽位写哨兵值，避免空串（StartsWith("") 会命中所有库）
            var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < prefixes.Length; i++)
            {
                overrides[$"{settingPath}:{i}"] = i < kept.Count ? kept[i] : DisabledScanPrefix;
            }

            builder.Configuration.AddInMemoryCollection(overrides);

            Console.WriteLine($"[BaseCore] 提示：AppSettings:SupportPackageNamePrefixs 里的 {string.Join("、", dropped)} " +
                "不是可加载的程序集名（聚合包内没有同名 dll，Furion 扫描会抛 FileNotFoundException），已自动忽略。" +
                "模块程序集由 AppSettings:ExternalAssemblies 注入，不需要这个前缀。");
        }

        /// <summary>占位前缀：不会命中任何依赖库（仅用于覆盖被摘掉的扫描前缀槽位）</summary>
        private const string DisabledScanPrefix = "__basecore_disabled_prefix__";

        private static bool CanLoadAsAssembly(string assemblyName)
        {
            try
            {
                return Assembly.Load(new AssemblyName(assemblyName)) is not null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 自定义初始化（历史入口，等价于 <see cref="AddBaseCore"/>）
        /// </summary>
        public static WebApplicationBuilder AddCustomInit(this WebApplicationBuilder builder)
            => builder.AddBaseCore();

        /// <summary>
        /// BaseCore 组合装配：模块扫描 + Core + Api + Data
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="configure">代码级定制开关（覆盖 appsettings 的 <c>BaseCore</c> 段）</param>
        public static WebApplicationBuilder AddBaseCore(this WebApplicationBuilder builder, Action<BaseCoreOptions>? configure = null)
        {
            var options = BaseCoreOptions.FromConfiguration(builder.Configuration);
            configure?.Invoke(options);

            // 供 app 侧 UseBaseCore 复用同一份开关
            builder.Services.AddSingleton(options);

            // 代码级覆盖种子开关（配置里没有对应项时用它）
            if (options.EnableSeed.HasValue)
            {
                BaseCoreRuntime.SeedOverride = options.EnableSeed;
            }

            // 必须在任何 Furion 静态成员（App.Settings / App.Configuration）被访问之前执行，
            // 否则 App 静态构造已经算好了扫描清单，这里的配置不会生效。
            if (options.EnableApiScan)
            {
                AddPackageAssembliesToScan(builder, options.ApiAssemblies);
            }

            builder
                .AddBaseCoreCore(options)
                .AddBaseCoreApi(options)
                .AddBaseCoreData(options);

            // 可选模块（消息中心等）是基础框架的初始化职责，不该让调用方记着写一行 AddXxx()：
            // 漏写会在运行期炸成 “Unable to resolve service for type 'IMessageInboxService'”。
            // 各模块的 AddXxx() 自带幂等标记，宿主显式又调一次也不会重复注册。
            RegisterOptionalModules(builder);

            return builder;
        }

        /// <summary>
        /// 随聚合包分发的可选模块程序集名（找不到就跳过，所以不破坏「可选包」特性）。
        /// </summary>
        /// <remarks>
        /// 新增一个模块的步骤：模块项目实现 <see cref="IBaseCoreModule"/>（public、无参可构造），
        /// 把它的程序集名加到这里，并让模块的 <c>AddXxx()</c> 用
        /// <see cref="BaseCoreModuleExtensions.IsBaseCoreModuleRegistered"/> 做幂等。
        /// </remarks>
        private static readonly string[] OptionalModuleAssemblies =
        {
            // 消息中心：后台界面的站内信 / 模板 / 订阅 / 发送日志页面依赖它注册的服务。
            "BaseCore.Messaging.Application",
            // 文件存储：登记「随站点启动」的 MinIO 后台服务（MinioServerLauncher）。
            // 不登记的话，引用 BaseCore 包的站点即使产物里带了 MinIO\minio.exe 也不会被拉起。
            "BaseCore.File.Application",
        };

        /// <summary>
        /// 发现并装配可选模块（按程序集名约定 + 反射调用，框架因此不产生编译期依赖）。
        /// </summary>
        private static void RegisterOptionalModules(WebApplicationBuilder builder)
        {
            foreach (var assemblyName in OptionalModuleAssemblies)
            {
                Assembly assembly;
                try
                {
                    // 消费方没引用这个模块时 Load 会抛，直接跳过
                    assembly = Assembly.Load(new AssemblyName(assemblyName));
                }
                catch (Exception)
                {
                    continue;
                }

                Type[] types;
                try
                {
                    types = assembly.GetExportedTypes();
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var type in types)
                {
                    if (type.IsAbstract || type.IsInterface) continue;
                    if (!typeof(IBaseCoreModule).IsAssignableFrom(type)) continue;
                    if (type.GetConstructor(Type.EmptyTypes) is null) continue;

                    if (Activator.CreateInstance(type) is not IBaseCoreModule module) continue;
                    if (builder.Services.IsBaseCoreModuleRegistered(module.Name)) continue;

                    module.Configure(builder);
                    builder.Services.MarkBaseCoreModuleRegistered(module.Name);
                    Console.WriteLine($"[BaseCore] 已自动装配可选模块：{module.Name}（宿主无需显式调用 Add 方法）。");
                }
            }
        }

        /// <summary>
        /// Core 层：配置文件、转发头、Redis、限流、CORS、JSON 序列化
        /// </summary>
        public static WebApplicationBuilder AddBaseCoreCore(this WebApplicationBuilder builder, BaseCoreOptions? options = null)
        {
            options ??= BaseCoreOptions.FromConfiguration(builder.Configuration);

            // JWT 配置（JWTSettings）按约定独立放在 jwt.json 中，但 Furion/ASP.NET Core 都不会自动加载它。
            // 必须在这里显式加入配置管道，否则 JWTSettings 缺失时：
            //   1) Furion 回落到内置默认签名密钥（公开常量，任何人都能拿它伪造 token）；
            //   2) JWTConfigHelper.ExpiredTime / RedisExpiredTime 全部取到 0，自动续期签发出的 token 立即过期。
            AddJwtSettingsFile(builder);

            // S1-6：HS256 共享密钥是最常见的误配，启动时把风险说清楚（不阻断）
            JwtKeyProvider.WarnIfSymmetric(builder.Configuration);

            ConfigureForwardedHeaders(builder);

            // S2-6：Serilog 主通道（控制台 + 滚动文件）；LogSaveHelper 的文本文件降级为兜底。
            // 装配顺序放在 Furion Inject / Redis 之前，启动早期的提示（JWT 风险、DBConfig 缺失等）也能进结构化日志。
            // 关闭方式两种（任一为 false 即关闭）：BaseCore:Logging:Enabled（推荐，与 FileEnabled/Path 同段）
            // 或扁平开关 BaseCore:EnableLogging（与 Options 的 EnableLogging 属性对齐）。
            var loggingEnabled = options.EnableLogging &&
                                 (builder.Configuration.GetValue<bool?>("BaseCore:Logging:Enabled") ?? true);
            builder.AddBaseCoreLogging(loggingEnabled);

            builder.Inject();

            if (options.EnableRedis)
            {
                builder.AddRedis();
            }

            if (options.EnableRateLimit)
            {
                builder.AddIpRateLimit();
            }

            builder.Services.AddCorsAccessor();

            builder.Services.AddHttpContextAccessor();

            // 2. 如果你用的是 ASP.NET Core Web API，还需要配置系统默认的 JSON 序列化
            builder.Services.ConfigureHttpJsonOptions(jsonOptions =>
            {
                jsonOptions.SerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
            });

            return builder;
        }

        /// <summary>
        /// Api 层：JWT 认证与接口级授权、控制器、三个过滤器、统一结果
        /// </summary>
        public static WebApplicationBuilder AddBaseCoreApi(this WebApplicationBuilder builder, BaseCoreOptions? options = null)
        {
            options ??= BaseCoreOptions.FromConfiguration(builder.Configuration);

            if (options.EnableJwt)
            {
                builder.Services.AddJwt<JwtHandler>(enableGlobalAuthorize: options.EnablePermission, jwtBearerConfigure: o => ConfigureJwtBearerEvents(o, builder.Configuration)); // JWT授权
            }

            builder.Services.AddControllers(controllerOptions =>
            {
                if (!options.EnableFilters)
                {
                    return;
                }

                // 操作日志：记录平台 / 租户管理端的重要写操作（新增、修改、删除、状态变更、审核、初始化、生成、导入导出），
                // 写入 SYS_OPERATION_LOG，供「平台操作日志」「操作日志」两页查询。
                controllerOptions.Filters.Add<BaseCore.Core.Filter.OperationLog.OperationLogFilter>();

                // 按钮「是否可见」的服务端兜底：菜单管理里关掉的按钮，接口也一并拒绝（超管同样生效）。
                // 放在这里而不是 JwtHandler，是因为鉴权链路约定只读 Redis 登录缓存、不回查数据库。
                controllerOptions.Filters.Add<BaseCore.Core.Filter.ButtonVisibility.ButtonVisibilityFilter>();

                // 外部接口访问日志：只记用 API Token 认证进来的请求（方法 / 路径 / 状态码 / 耗时 / IP / 令牌编码），
                // 写入 API_ACCESS_LOG，供「日志管理」页按令牌、路径、状态码查询。
                controllerOptions.Filters.Add<BaseCore.Core.Filter.InterfaceLog.ApiAccessLogFilter>();

                // 在途请求去重：挡住「按钮连点 / 双击提交 / 两个标签页同时点保存」造成的重复写入。
                // 同一用户 + 同一接口 + 同一请求体在 15 秒内只放行第一个，其余直接返回 429「操作正在处理中」。
                // 只拦写方法；上传流、标了 [DisableDuplicateSubmit] 的接口放行；Redis 故障时失败开放。
                controllerOptions.Filters.Add<BaseCore.Core.Filter.DuplicateSubmit.DuplicateSubmitFilter>();
            })
            .AddJsonOptions(jsonOptions =>
            {
                // 默认的 JavaScriptEncoder 会把所有非 ASCII 字符（含中文）转义成 \uXXXX，
                // 接口报错时前端看到的是 {"message":"\u4EE4\u724C\u65E0\u6548..."} 而不是中文提示。
                // 注意：上面的 ConfigureHttpJsonOptions 只作用于 Minimal API，
                // MVC（含 Furion 统一结果提供器、JsonResult 输出）走的是这里的 JsonOptions，必须单独设置。
                jsonOptions.JsonSerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
            });

            builder.Services.AddInject();

            // 系统日志写入通道的默认实现：直写库。消息模块启用时由 AddBaseCoreMessaging 整体替换为
            // 「发件箱 + basecore.log 队列」的异步写法（失败自动回落直写），过滤器不必感知。
            builder.Services.AddSingleton<ISystemLogWriter, DirectDbLogWriter>();

            // 定时任务执行日志（SYS_JOB_LOG）的默认通道：直写库。消息模块启用时同样被替换成
            // 「发件箱 + basecore.job.log 队列」，调度侧回传接口不必感知。
            builder.Services.AddSingleton<IJobLogWriter, DirectDbJobLogWriter>();

            // 角色授权保存后刷新「受影响用户已登录会话」里的权限码快照：接口级授权只比对缓存里的
            // PermissionCodes，不刷新的话被授权的用户要重新登录才生效（现象是「已经授权了还是 403」）。
            // 接口定义在 DBCore.Domain，实现（LoginPermissionCache）已随 2026-11 解耦搬到 Biz.Domain，
            // 由 Biz.Domain 自己的 DomainStartup 注册——Core 不再引用 Biz，避免 Core → Biz 反向依赖。

            if (options.EnableUnifyResult)
            {
                // 替换默认的统一结果提供器（这就是正确的配置方法）
                builder.Services.AddUnifyResult<CustomUnifyResultProvider>();
            }

            // 错误响应模型开关（BaseCore:ErrorModel）：默认 Unify（ApiRepData 信封），
            // 只有显式选 ProblemDetails 才注册 RFC 7807 管线（此时异常不再经过统一结果）。
            if (string.Equals(builder.Configuration["BaseCore:ErrorModel"], "ProblemDetails", StringComparison.OrdinalIgnoreCase))
            {
                builder.Services.AddProblemDetails();
            }

            return builder;
        }

        /// <summary>
        /// Data 层：SqlSugar 连接、AOP（软删/租户过滤、SQL 日志）、事务
        /// </summary>
        public static WebApplicationBuilder AddBaseCoreData(this WebApplicationBuilder builder, BaseCoreOptions? options = null)
        {
            options ??= BaseCoreOptions.FromConfiguration(builder.Configuration);

            if (options.EnableData)
            {
                builder.Services.DBAopInit();

                // 日志保留期清理：按 SYS_CONFIG 的 sys.logRetention（默认 180 天）分批物理删除历史日志。
                // 它与「日志是否走 MQ」解耦——消息模块没开，日志直写库，同样需要清理。
                builder.Services.Configure<LogRetentionOptions>(builder.Configuration.GetSection(LogRetentionOptions.SectionName));
                builder.Services.AddHostedService<LogRetentionCleaner>();
            }

            return builder;
        }

        /// <summary>
        /// 转发头（X-Forwarded-For / X-Forwarded-Proto）与可信代理
        /// </summary>
        private static void ConfigureForwardedHeaders(WebApplicationBuilder builder)
        {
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
                else
                {
                    // 默认（空配置）= 不信任任何代理，这是安全的默认值；
                    // 但部署在 Nginx/Traefik/K8s Ingress 之后时，业务侧拿到的客户端 IP 会退化成代理 IP，
                    // 导致 IP 限流（IpRateLimiting）、单点登录互踢、AuthService.Validate 的 IP 一致性校验全部失真。
                    // 这里只做一次性提示，不改变"默认不信任"的安全语义。
                    Console.Error.WriteLine(
                        "[BaseCore] 提示：Security:KnownProxies / Security:KnownNetworks 均为空，当前不信任任何 X-Forwarded-For 来源。" +
                        "若部署在反向代理之后，请在这两个配置项中填写代理 IP/CIDR，否则客户端 IP 会退化为代理 IP" +
                        "（影响 IP 限流、在线互踢与 IP 校验）。");
                }
            });
        }

        /// <summary>
        /// JWT Bearer 事件：401/403 返回统一 JSON（中文不转义）
        /// </summary>
        private static void ConfigureJwtBearerEvents(JwtBearerOptions options, IConfiguration configuration)
        {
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

                    var res = System.Text.Json.JsonSerializer.Serialize(
                        CustomUnifyResultProvider.ApiResponse(context.Response.StatusCode, errors: "未认证或登录已失效，请重新登录"),
                        ManualJsonOptions);

                    return context.Response.WriteAsync(res);
                },
                OnForbidden = context =>
                {
                    Task resTask = Task.CompletedTask;
                    if (!context.Response.HasStarted)
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        context.Response.ContentType = "application/json";

                        var res = System.Text.Json.JsonSerializer.Serialize(
                            CustomUnifyResultProvider.ApiResponse(context.Response.StatusCode, errors: "禁止访问"),
                            ManualJsonOptions);
                        resTask = context.Response.WriteAsync(res);
                    }

                    return resTask;
                }
            };

            // S1-6：非对称算法（RS*/PS*/ES*）时按 kid 选择公钥，
            // 并确保对称密钥不参与校验，避免「换了 RS256 但 HS256 伪造令牌仍能通过」。
            JwtKeyProvider.Configure(options, configuration);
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

                // 1.1 2026-11：限流计数键也带应用前缀。限流包的计数键是
                //     base64(SHA1($"{RateLimitCounterPrefix}_{IP}_{周期}[_{端点}]"))，同一台服务器上
                //     多个应用共用一个 Redis 时，默认前缀会让两个应用的匿名调用互相吃掉配额。
                builder.Services.PostConfigure<IpRateLimitOptions>(options =>
                {
                    if (AppKeyScope.Enabled)
                    {
                        options.RateLimitCounterPrefix = AppKeyScope.Scope(options.RateLimitCounterPrefix);
                    }
                });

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

                // 2026-11：应用级命名空间。同一台服务器上多个引用 BaseCore 的应用连同一个 Redis 时，
                // 没有前缀就会共用会话/设备索引/刷新令牌黑名单等键（表现为「A 应用登录把 B 应用踢下线」）。
                // 前缀来自配置 AppCode（或 BaseCore:AppCode）；留空 = 保持旧行为，不做隔离。
                if (AppKeyScope.Enabled)
                {
                    options.InstanceName = AppKeyScope.Prefix;
                }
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

            var loaded = false;
            foreach (var file in candidates.Distinct())
            {
                if (!System.IO.File.Exists(file))
                {
                    continue;
                }

                builder.Configuration.AddJsonFile(file, optional: true, reloadOnChange: false);
                loaded = true;
                break;
            }

            // 既没有 jwt.json、appsettings 里也没有 JWTSettings 时给出显式告警，避免又静默使用 Furion 内置默认签名密钥
            if (!loaded && !builder.Configuration.GetSection("JWTSettings").Exists())
            {
                Console.Error.WriteLine("[BaseCore] 告警：未找到 jwt.json，且配置中缺少 JWTSettings 段。" +
                    "JWT 将使用 Furion 内置默认签名密钥（公开值，可伪造令牌），且过期时间会回落到内置默认值。");
                return;
            }

            ApplyJwtKeyFiles(builder);
        }

        /// <summary>
        /// 把 PEM 密钥文件读进配置（S1-6：私钥只留在部署机上，不进仓库、不写进 jwt.json）
        /// </summary>
        /// <remarks>
        /// 读取 <c>JWTSettings:IssuerSigningPrivateKeyFile</c>（私钥）与可选的
        /// <c>JWTSettings:PublicKeyFile</c>（公钥），以内存配置覆盖同名设置；相对路径先找
        /// 内容根目录、再找程序目录。非对称算法缺少私钥/公钥时**启动即失败**：
        /// Furion 在缺私钥时会退化成用公钥签名，签出来的令牌自己都验不过，等到登录接口才 500 更难排查。
        /// </remarks>
        private static void ApplyJwtKeyFiles(WebApplicationBuilder builder)
        {
            var config = builder.Configuration;
            var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            var publicFile = config["JWTSettings:PublicKeyFile"];
            if (!string.IsNullOrWhiteSpace(publicFile))
            {
                overrides["JWTSettings:IssuerSigningKey"] = ReadPemFile(builder, publicFile, "JWTSettings:PublicKeyFile");
            }

            var privateFile = config["JWTSettings:IssuerSigningPrivateKeyFile"];
            if (!string.IsNullOrWhiteSpace(privateFile))
            {
                overrides["JWTSettings:IssuerSigningPrivateKey"] = ReadPemFile(builder, privateFile, "JWTSettings:IssuerSigningPrivateKeyFile");
            }

            if (overrides.Count > 0)
            {
                config.AddInMemoryCollection(overrides);
            }

            var algorithm = config["JWTSettings:Algorithm"] ?? "HS256";
            if (!IsAsymmetricAlgorithm(algorithm))
            {
                return;
            }

            var privateKey = config["JWTSettings:IssuerSigningPrivateKey"];
            if (string.IsNullOrWhiteSpace(privateKey) || !privateKey.Contains("PRIVATE KEY", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"JWTSettings:Algorithm 为 {algorithm}，但没有可用的私钥。" +
                    "请设置 JWTSettings:IssuerSigningPrivateKeyFile（PEM 私钥文件，推荐）或 JWTSettings:IssuerSigningPrivateKey。");
            }

            var publicKey = config["JWTSettings:IssuerSigningKey"];
            if (string.IsNullOrWhiteSpace(publicKey) || !publicKey.Contains("BEGIN", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"JWTSettings:Algorithm 为 {algorithm}，但 IssuerSigningKey 不是 PEM 公钥。" +
                    "请把公钥内联到 jwt.json 的 IssuerSigningKey，或设置 JWTSettings:PublicKeyFile 指向公钥文件。");
            }
        }

        private static bool IsAsymmetricAlgorithm(string algorithm)
            => algorithm.StartsWith("RS", StringComparison.OrdinalIgnoreCase)
               || algorithm.StartsWith("PS", StringComparison.OrdinalIgnoreCase)
               || algorithm.StartsWith("ES", StringComparison.OrdinalIgnoreCase);

        private static string ReadPemFile(WebApplicationBuilder builder, string path, string settingName)
        {
            var candidates = Path.IsPathRooted(path)
                ? new[] { path }
                : new[]
                {
                    Path.Combine(builder.Environment.ContentRootPath, path),
                    Path.Combine(AppContext.BaseDirectory, path),
                };

            foreach (var file in candidates.Distinct())
            {
                if (System.IO.File.Exists(file))
                {
                    return System.IO.File.ReadAllText(file).Trim();
                }
            }

            throw new InvalidOperationException($"{settingName} 指向的密钥文件不存在：{string.Join(" 或 ", candidates)}");
        }
    }
}
