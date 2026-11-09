using BaseCore.Admin.Infrastructure;
using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace BaseCore.Admin.Extensions
{
    /// <summary>
    /// 后台界面的宿主接线：<c>builder.Services.AddBaseCoreAdmin()</c> + <c>app.MapBaseCoreAdmin()</c>。
    /// </summary>
    public static partial class BaseCoreAdminExtensions
    {
        #region 宿主接线（服务注册 / 端点挂载 / 区域守卫）

        /// <summary>登录请求模式</summary>
        public const string ModeTenant = "tenant";

        /// <summary>登录请求模式（平台）</summary>
        public const string ModePlatform = "platform";

        /// <summary>
        /// 注册后台界面所需服务（BootstrapBlazor、Cookie 认证、会话存储、API 客户端、Razor 组件）。
        /// </summary>
        public static IServiceCollection AddBaseCoreAdmin(this IServiceCollection Services, Action<BaseCoreAdminOptions>? Configure = null)
        {
            var options = new BaseCoreAdminOptions();
            Configure?.Invoke(options);
            if (string.IsNullOrWhiteSpace(options.RoutePrefix))
            {
                options.RoutePrefix = "/admin";
            }

            options.RoutePrefix = "/" + options.RoutePrefix.Trim('/');

            Services.AddSingleton(options);

            // BootstrapBlazor 组件库（静态资源随包以 _content/BootstrapBlazor/** 暴露）
            Services.AddBootstrapBlazor();

            // 界面 → 框架 API 的本地回环客户端：不自动跟随跳转、不保存 Cookie，避免把界面 Cookie 再带回去
            Services.AddHttpClient(UiApiClient.HttpClientName, client =>
                {
                    client.Timeout = TimeSpan.FromSeconds(Math.Max(5, options.ApiTimeoutSeconds));
                })
                .RemoveAllResilienceHandlers()
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
                });

            Services.AddSingleton<UiEndpointResolver>();
            // 会话存储：额外注入宿主已注册的单例 Redis 连接，供「不刷新滑动过期」的存在性检查用
            // （后台巡检与在线用户探活要能真的看出会话过期，见 UiSessionStore.ExistsAsync）
            Services.AddSingleton(sp => new UiSessionStore(
                sp.GetRequiredService<IDistributedCache>(),
                sp.GetService<IConnectionMultiplexer>()));
            Services.AddScoped<UiSessionAccessor>();
            Services.AddScoped<UiApiClient>();
            // 数据字典缓存：一个页签（电路）里字典只取一次，页面打开时批量取齐，刷新不再请求
            Services.AddScoped<UiDictCache>();
            // 「这台设备现在登录着谁」：登录页按设备自动恢复登录，以及登录页提示条的取数
            Services.AddScoped<DeviceSessionResolver>();
            Services.AddScoped<UiBrandProvider>();
            // 界面权限判定：按登录时下发的菜单权限码控制按钮显隐
            Services.AddScoped<UiPermissionService>();
            // 内容区页签：按电路保存“访问过哪些页面”，切换/关闭只影响当前会话
            Services.AddScoped<UiTabService>();
            // 页签级网格现场（行 + 查询条件）：切页签回来整份还原，菜单没勾「切换时刷新界面」时不再重新查
            Services.AddScoped<UiGridTabCache>();
            // 会话失效广播：ApiClient 判定失效 → 布局弹窗 + 5 秒后跳登录页
            Services.AddScoped<UiSessionEvents>();
            // 气泡提示（Toast）：布局层挂一次宿主，任何页面/组件都能 Toast.Show("…")
            Services.AddScoped<UiToastService>();
            // 确认弹窗：替换浏览器原生 confirm，布局层挂一次宿主，调用方 await Confirm.AskAsync(...)
            Services.AddScoped<UiConfirmService>();
            // 接口报错对话框：UiApiClient 失败时弹固定宽度的框（消息ID + 错误原文），布局层挂一次宿主
            Services.AddScoped<UiAlertService>();

            // 内部 Socket（SignalR）：与前端双向通讯 + 单点登录踢人。
            // 连接登记表与推送器必须是单例——它们描述的是“整个进程里谁在线”，不能跟着电路走。
            Services.AddSignalR();
            Services.AddSingleton<InternalSocketRegistry>();
            // 跨实例广播：多服务（多副本）部署时，踢人指令要能到达「连接不在本进程」的实例。
            // 连接用的是宿主已经注册的单例 IConnectionMultiplexer（AddRedis 里那一份），这里不新建连接；
            // 宿主没接 Redis 时它是 null，广播自动退化为「只在本进程内推送」。
            Services.AddSingleton(sp => new InternalSocketBackplane(
                sp.GetService<IConnectionMultiplexer>(),
                sp.GetRequiredService<ILogger<InternalSocketBackplane>>()));
            Services.AddSingleton<InternalSocketNotifier>();
            // 业务层（BaseCore.Base 的在线用户控制器）只认这个接口，实现在本工程：
            // 强制下线时立刻推 forceLogout，被踢的浏览器不用等下一次接口调用的 401。
            Services.AddSingleton<IUiForceLogoutPusher>(sp => sp.GetRequiredService<InternalSocketNotifier>());
            // 在线列表探活：SYS_ONLINE 里「连接早就没了、会话也过期了」的幽灵行要靠它识别
            Services.AddSingleton<UiOnlineSessionProbe>();
            Services.AddSingleton<IUiOnlineSessionProbe>(sp => sp.GetRequiredService<UiOnlineSessionProbe>());

            // 两个后台任务（Program.cs 里显式登记：Furion 的 builder.Inject 路径不会自动 AddHostedService）
            // ①跨实例指令中继：订阅 Redis 频道，把别的实例发来的踢人/广播指令落到本进程的连接上；
            // ②界面会话巡检：定期检查本进程的连接背后会话是否还活着，过期就主动推下线。
            Services.AddHostedService<InternalSocketBackplaneRelay>();
            Services.AddHostedService<UiSessionWatchdog>();

            Services.AddCascadingAuthenticationState();
            Services.AddRazorComponents().AddInteractiveServerComponents();

            // ① 全局默认方案改成"按路径转发"的智能方案（必须在 Furion 的 AddJwt 之后执行）
            // ② 界面路径 → Cookie 方案，其余路径 → 原来的 JwtBearer 方案
            Services.AddAuthentication(auth =>
                {
                    auth.DefaultScheme = UiAuthentication.SmartScheme;
                    auth.DefaultAuthenticateScheme = UiAuthentication.SmartScheme;
                    auth.DefaultChallengeScheme = UiAuthentication.SmartScheme;
                })
                .AddPolicyScheme(UiAuthentication.SmartScheme, "界面 Cookie / 接口 JWT 自动分流", scheme =>
                {
                    scheme.ForwardDefaultSelector = context =>
                        context.Request.Path.StartsWithSegments(options.RoutePrefix)
                            ? UiAuthentication.Scheme
                            : JwtBearerDefaults.AuthenticationScheme;
                })
                .AddCookie(UiAuthentication.Scheme, cookie =>
                {
                    cookie.Cookie.Name = options.CookieName;
                    cookie.Cookie.HttpOnly = true;
                    cookie.Cookie.SameSite = SameSiteMode.Lax;
                    cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    cookie.LoginPath = options.RoutePrefix + "/login";
                    cookie.LogoutPath = options.RoutePrefix + "/logout";
                    cookie.AccessDeniedPath = options.RoutePrefix + "/denied";
                    cookie.SlidingExpiration = true;
                    cookie.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(5, options.SessionIdleMinutes));

                    // 每次页面请求校验一次服务端会话是否还在：登出/被踢/令牌彻底失效时立即让 Cookie 失效
                    cookie.Events.OnValidatePrincipal = async context =>
                    {
                        var sessionId = context.Principal?.FindFirst(UiClaims.SessionId)?.Value;
                        var store = context.HttpContext.RequestServices.GetRequiredService<UiSessionStore>();
                        var session = await store.GetAsync(sessionId, context.HttpContext.RequestAborted);
                        if (session is null)
                        {
                            context.RejectPrincipal();
                            await context.HttpContext.SignOutAsync(UiAuthentication.Scheme);
                        }
                    };
                });

            Services.AddAuthorization(authorization =>
            {
                authorization.AddPolicy(UiAuthentication.PlatformPolicy, policy => policy
                    .AddAuthenticationSchemes(UiAuthentication.Scheme)
                    .RequireAuthenticatedUser()
                    .RequireClaim(UiClaims.IsPlatformUser, "true"));

                authorization.AddPolicy(UiAuthentication.TenantPolicy, policy => policy
                    .AddAuthenticationSchemes(UiAuthentication.Scheme)
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context =>
                        !string.Equals(context.User.FindFirst(UiClaims.IsPlatformUser)?.Value, "true", StringComparison.OrdinalIgnoreCase)));
            });

            return Services;
        }

        /// <summary>
        /// 挂载后台界面：Razor 组件、静态资源、登录/登出端点。
        /// </summary>
        public static WebApplication MapBaseCoreAdmin(this WebApplication App)
        {
            var options = App.Services.GetService<BaseCoreAdminOptions>() ?? new BaseCoreAdminOptions();
            var prefix = "/" + options.RoutePrefix.Trim('/');

            // 区域守卫：必须在 UseAuthentication（宿主的 AddCustomInit 里注册）之后执行，
            // 这里能直接读 ctx.User（默认智能方案已按路径把 /admin 请求转到 Cookie 方案）。
            // 放在组件授权之外是有原因的：Razor 组件的 [Authorize] 不能指定认证方案，
            // 且 Furion 的 AppAuthorizeHandler 会参与每一次策略求值，容易在渲染期把响应写坏。
            App.Use(async (ctx, next) =>
            {
                var path = ctx.Request.Path;
                if (!path.StartsWithSegments(prefix))
                {
                    await next(ctx);
                    return;
                }

                var value = path.Value ?? string.Empty;

                // 按设备恢复登录：这台设备（设备 Cookie）上的会话还在线，就用它**重新签一次登录 Cookie**。
                // 这里必须真签：以前只 302 到首页、Cookie 还是旧的那张死票，守卫下一次就会因为「未认证」把它
                // 弹回登录页，于是「当前设备已登录 → 点继续进入 → 又回登录页」成为死循环（用户报的点了进不去）。
                // bc_resume 是防环路标记：跳过去又被踢回登录页时，短时间内不再自动跳，改成正常显示表单。
                var isLoginPage = value.Equals(prefix + "/login", StringComparison.OrdinalIgnoreCase)
                    || value.Equals(prefix + "/login/", StringComparison.OrdinalIgnoreCase);

                async Task<DeviceSessionInfo?> TryResumeAsync()
                {
                    if (!options.ResumeDeviceSession)
                    {
                        return null;
                    }

                    var resumeResolver = ctx.RequestServices.GetService<DeviceSessionResolver>();
                    var resumeStore = ctx.RequestServices.GetService<UiSessionStore>();
                    if (resumeResolver is null || resumeStore is null)
                    {
                        return null;
                    }

                    var info = await resumeResolver.ResolveAsync(ctx, ctx.RequestAborted);
                    if (info is null)
                    {
                        return null;
                    }

                    // ResolveAsync 只读出展示信息（不含令牌/权限），续登要按会话 ID 取回完整会话再签 Cookie
                    var resumeSession = await resumeStore.GetAsync(info.SessionId, ctx.RequestAborted);
                    if (resumeSession is null)
                    {
                        return null;
                    }

                    // SignInAsync 只写响应 Cookie，不会改当前请求的 ctx.User ——
                    // 不手动赋值的话，这次预渲染的组件仍按「未认证」跑（会话 ID 读不到，接口直接 401）
                    ctx.User = await SignInSessionAsync(ctx, options, info.SessionId, resumeSession);
                    return info;
                }

                if (isLoginPage
                    && HttpMethods.IsGet(ctx.Request.Method)
                    && !ctx.Request.Query.ContainsKey("switch"))
                {
                    if (!ctx.Request.Cookies.ContainsKey(ResumeGuardCookie))
                    {
                        var resumed = await TryResumeAsync();
                        if (resumed is not null)
                        {
                            AppendResumeGuardCookie(ctx, prefix);
                            ctx.Response.Redirect(resumed.HomePath);
                            return;
                        }
                    }
                    else
                    {
                        // 带着标记进来 = 上次自动跳转又被弹回来了（会话刚失效），清掉标记让登录页正常显示
                        ctx.Response.Cookies.Delete(ResumeGuardCookie, new CookieOptions { Path = prefix });
                    }
                }

                var isAnonymous = value.StartsWith(prefix + "/login", StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith(prefix + "/denied", StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith(prefix + "/api/", StringComparison.OrdinalIgnoreCase);
                if (isAnonymous)
                {
                    await next(ctx);
                    return;
                }

                if (ctx.User?.Identity?.IsAuthenticated != true)
                {
                    // 未认证但设备上的会话还在线：续签 Cookie 后照常渲染本页，不要让用户回登录页重来。
                    if (await TryResumeAsync() is not null)
                    {
                        if (ctx.Request.Cookies.ContainsKey(ResumeGuardCookie))
                        {
                            ctx.Response.Cookies.Delete(ResumeGuardCookie, new CookieOptions { Path = prefix });
                        }

                        await next(ctx);
                        return;
                    }

                    var returnUrl = Uri.EscapeDataString(ctx.Request.Path + ctx.Request.QueryString);
                    ctx.Response.Redirect(prefix + "/login?returnUrl=" + returnUrl);
                    return;
                }

                // 已认证但服务端会话已经没了（空闲过期 / 被踢 / Redis 重启）：别再让页面渲染出主框架——
                // 那会在第一个接口调用时弹「登录状态已失效」，用户看到的就是「点了继续进入却报失效」。
                // 有别的在线会话就换签过去（同一台设备换过账号时很常见），否则清 Cookie 回登录页。
                var sessionIdClaim = ctx.User.FindFirst(UiClaims.SessionId)?.Value;
                var livenessStore = ctx.RequestServices.GetService<UiSessionStore>();
                if (livenessStore is not null
                    && !await livenessStore.ExistsAsync(sessionIdClaim, ctx.RequestAborted))
                {
                    if (await TryResumeAsync() is not null)
                    {
                        // 重定向一次，让后续渲染用上刚签好的新 Cookie/claims
                        ctx.Response.Redirect(prefix + value[prefix.Length..] + ctx.Request.QueryString);
                        return;
                    }

                    await ctx.SignOutAsync(UiAuthentication.Scheme);
                    var expiredReturnUrl = Uri.EscapeDataString(ctx.Request.Path + ctx.Request.QueryString);
                    ctx.Response.Redirect(prefix + "/login?returnUrl=" + expiredReturnUrl);
                    return;
                }

                var isPlatform = string.Equals(ctx.User.FindFirst(UiClaims.IsPlatformUser)?.Value, "true", StringComparison.OrdinalIgnoreCase);
                var pageIsPlatform = value.StartsWith(prefix + "/plat", StringComparison.OrdinalIgnoreCase);
                // 内部 Socket 的地址不属于任何“页面区域”（平台/租户都要连），只要求已认证，不比区域
                var isInternalSocket = value.StartsWith(prefix + "/hub", StringComparison.OrdinalIgnoreCase);
                if (!isInternalSocket && isPlatform != pageIsPlatform)
                {
                    ctx.Response.Redirect(prefix + "/denied");
                    return;
                }

                if (ctx.Request.Cookies.ContainsKey(ResumeGuardCookie))
                {
                    // 已经进到真正的后台页面：自动跳转是成功的，标记撤掉，免得 20 秒内回登录页反而看到表单
                    ctx.Response.Cookies.Delete(ResumeGuardCookie, new CookieOptions { Path = prefix });
                }

                // Cookie 票据「滑动续期」：登录时票据有效期是固定的一段（默认 SessionIdleMinutes=120 分钟），
                // 页面里的接口调用走的是 JWT 头，不会碰这张票据；以前只有「续登」路径会重签，
                // 于是用户用着用着（票龄超过 120 分钟）一导航就被判未认证、弹回登录页
                // —— 这就是「登录一段时间后自动过期」。真正决定能不能继续用的是 Redis 里的界面会话
                // （上一段刚校验过），所以这里只续票据，不会把已过期的会话救活。
                if (livenessStore is not null && !string.IsNullOrWhiteSpace(sessionIdClaim))
                {
                    await RenewSessionCookieIfNeededAsync(ctx, options, sessionIdClaim!, livenessStore);
                }

                await next(ctx);
            });

            // 静态资源必须用 MapStaticAssets：Blazor 的框架脚本 _framework/blazor.web.js
            // 与 RCL 资源 _content/** 都来自静态 Web 资源清单（endpoints manifest），
            // 只调 UseStaticFiles 会漏掉它们 —— 表现为页面能渲染但 _framework/blazor.web.js 404，
            // 浏览器拿不到 Blazor 运行时，整页停在静态 SSR，所有 @onclick 按钮点了都没反应。
            App.MapStaticAssets();
            App.UseAntiforgery();

            App.MapRazorComponents<App>().AddInteractiveServerRenderMode();

            // 内部 Socket：前端登录后连 /admin/hub/internal（与页面同源，走 Cookie 身份，不额外发令牌）。
            // 用途：管理与租户界面之间的双向通讯，以及单点登录时把旧连接踢下线并弹窗。
            App.MapHub<InternalSocketHub>(prefix + "/hub/internal");

            // 导入导出代理：浏览器里只有 /admin/** 的 Cookie 身份，/api/** 只认 Bearer 令牌，
            // 所以“点导出”不能直接 navigate 到 /api/...（会 401）。这里在服务端用会话令牌把文件取回来，
            // 再原样吐给浏览器；导入同理（multipart 转发给 /api/UiDataTransfer/Import）。
            App.MapGet(prefix + "/api/transfer/template", async (UiApiClient Api, string code, string? title, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(code))
                {
                    return Results.BadRequest("缺少导入配置编码。");
                }

                var file = await Api.DownloadAsync(
                    "/api/UiDataTransfer/Template",
                    new Dictionary<string, object?> { ["code"] = code, ["title"] = title },
                    cancellationToken);
                return file is null
                    ? Results.StatusCode(StatusCodes.Status502BadGateway)
                    : Results.File(file.Bytes, file.ContentType ?? ExcelContentType, file.FileName ?? $"{title ?? code}模板.xlsx");
            });

            App.MapGet(prefix + "/api/transfer/export", async (UiApiClient Api, string code, string? title, string? filters, string? scope, string? sortField, bool? sortDesc, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(code))
                {
                    return Results.BadRequest("缺少导入配置编码。");
                }

                var body = new Dictionary<string, object?> { ["code"] = code, ["title"] = title };
                // filters 用和界面网格同一套写法：key=value;key2=value2，值可以带模式前缀
                // （eq:/like:/in:），这里只做拆分，模式由后端解释。
                var parsed = ParseTransferFilters(filters);
                if (parsed.Count > 0)
                {
                    body["filters"] = parsed;
                }

                // scope 决定这些条件筛哪张表（左右结构里右侧是明细表，和主表可能同名列）
                if (!string.IsNullOrWhiteSpace(scope))
                {
                    body["scope"] = scope;
                }

                if (!string.IsNullOrWhiteSpace(sortField))
                {
                    body["sortField"] = sortField;
                }

                if (sortDesc is not null)
                {
                    body["sortDesc"] = sortDesc.Value;
                }

                var (file, error) = await Api.DownloadExAsync("/api/UiDataTransfer/Export", body, cancellationToken);
                if (file is null)
                {
                    // 把后端的原因（例如“导出数据超过 5000 行，请先筛选”）原样吐给浏览器：
                    // 只回一个空白 502 的话，用户点导出看到的就是一片白屏。
                    return Results.Text(string.IsNullOrWhiteSpace(error) ? "导出失败：后端没有返回文件。" : error!, "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
                }

                return Results.File(file.Bytes, file.ContentType ?? ExcelContentType, file.FileName ?? $"{title ?? code}-{DateTime.Now:yyyyMMddHHmmss}.xlsx");
            });

            // 文件预览/下载代理（预览页 /admin/file/preview/{id} 用）。
            // 与上面的导入导出同一个原因：<img>/<video>/<iframe> 只能发 GET，而浏览器在 /admin/**
            // 下是 Cookie 身份、/api/** 只认 Bearer 令牌，直连 /api/File/Download 必然 401。
            // 所以这里由服务端用会话令牌把字节取回来，再原样（含内容类型）吐给浏览器。
            App.MapGet(prefix + "/api/file/content", async (
                UiApiClient Api,
                decimal id,
                bool? download,
                bool? asText,
                CancellationToken cancellationToken) =>
            {
                if (id <= 0)
                {
                    return Results.BadRequest("缺少文件主键。");
                }

                var file = await Api.DownloadAsync(
                    "/api/File/Download",
                    new Dictionary<string, object?> { ["id"] = id },
                    cancellationToken);
                if (file is null)
                {
                    // 文件不存在、已删除，或会话令牌失效（UiApiClient 内部已记日志），统一按上游失败处理。
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                }

                // asText：文本预览必须强制 text/plain。库里存的内容类型可能是
                // application/octet-stream，那样浏览器会当附件下载，iframe 里只剩空白框。
                var contentType = asText == true
                    ? "text/plain; charset=utf-8"
                    : (file.ContentType ?? "application/octet-stream");

                return download == true
                    ? Results.File(file.Bytes, contentType, file.FileName ?? ("file-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)), enableRangeProcessing: true)
                    : Results.File(file.Bytes, contentType, enableRangeProcessing: true);
            });

            // 登录页刷新验证码（浏览器端调用）：登录失败时只换一张图，不整页刷新。
            App.MapGet(prefix + "/api/captcha", async (UiApiClient Api, CancellationToken cancellationToken) =>
            {
                var captcha = await Api.PostAnonymousAsync<CaptchaImageOut>("/api/Captcha/Get", new Dictionary<string, object?>(), cancellationToken);
                return captcha.Succeeded && captcha.Data is not null
                    ? Results.Json(new { captchaId = captcha.Data.CaptchaId, image = captcha.Data.Base64Image })
                    : Results.Json(new { captchaId = string.Empty, image = string.Empty });
            }).AllowAnonymous();

            App.MapPost(prefix + "/api/transfer/import", async (HttpContext Http, UiApiClient Api, CancellationToken cancellationToken) =>
            {
                if (!Http.Request.HasFormContentType)
                {
                    return Results.Json(new { succeeded = false, errors = new[] { "请求必须是表单文件上传。" } });
                }

                var form = await Http.Request.ReadFormAsync(cancellationToken);
                var code = form["code"].ToString();
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(code))
                {
                    return Results.Json(new { succeeded = false, errors = new[] { "缺少导入配置编码。" } });
                }

                if (file is null || file.Length == 0)
                {
                    return Results.Json(new { succeeded = false, errors = new[] { "请选择要导入的 Excel 文件。" } });
                }

                await using var stream = file.OpenReadStream();
                var result = await Api.PostFormAsync<JsonElement>(
                    "/api/UiDataTransfer/Import",
                    new Dictionary<string, string> { ["code"] = code },
                    stream,
                    file.FileName,
                    file.ContentType,
                    cancellationToken);

                if (result.Succeeded && result.Data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                {
                    // 原样返回框架的导入结果（ImportResult），浏览器脚本按同一个 DTO 反序列化
                    return Results.Text(result.Data.GetRawText(), "application/json");
                }

                var message = string.IsNullOrWhiteSpace(result.Message) ? "导入失败。" : result.Message!;
                return Results.Json(new { succeeded = false, errors = new[] { message } });
            });

            // 登录：普通 HTML 表单 POST（静态 SSR 阶段），成功后写 HttpOnly Cookie 再跳转
            App.MapPost(prefix + "/api/login", async (HttpContext Http, UiSessionStore Store, UiApiClient Api, ILoggerFactory LoggerFactory) =>
            {
                var logger = LoggerFactory.CreateLogger("BaseCore.Admin.Login");
                var form = await Http.Request.ReadFormAsync(Http.RequestAborted);
                var mode = form["mode"].ToString();
                var account = form["account"].ToString();
                var password = form["password"].ToString();
                var tenantId = form["tenantId"].ToString();

                // 浏览器端 login.js 用 fetch 提交时不要重定向：重定向会让整页重载，
                // 用户刚输入的账号/密码/验证码全部丢掉，体验上就是“输错一次就刷新页面”。
                // 这里按请求头区分：fetch → 返回 JSON（页内提示 + 只刷新验证码）；普通表单 → 保持 302。
                var isAjax = string.Equals(Http.Request.Headers["X-Requested-With"].ToString(), "fetch", StringComparison.OrdinalIgnoreCase);
                IResult Fail(string message) => isAjax
                    ? Results.Json(new { succeeded = false, message })
                    : Results.Redirect(prefix + "/login?error=" + Uri.EscapeDataString(message));

                if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(password))
                {
                    return Fail("请输入账号与密码。");
                }

                if (string.Equals(mode, ModeTenant, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(tenantId))
                {
                    return Fail("租户登录需要填写租户编码。");
                }

                // 验证码：界面登录入口必须过这一步（框架的 /api/Auth/Login 与 /api/PlatAuth/Login
                // 是给程序调用的内部接口，本来就没有浏览器可展示验证码，所以校验放在界面这一层）。
                // 校验一次即失效，失败时页面整页重载并换一张新图。
                // 开关：存在 SYS_CONFIG 的 sys.loginCaptcha 行（平台一行 PLATFORM + 每个租户一行），
                // “系统配置”页可以直接勾选启停，改完下一次登录就生效，不用重启；
                // 没有配置行时退回 appsettings 的 Security:LoginCaptcha（默认 true，自动化回归临时关它）。
                var loginCaptcha = true;
                try
                {
                    // 界面层不直接查库（本程序集只引用 DTO，见 csproj 设计约束），
                    // 让框架侧解析一次作用域开关：平台登录查 PLATFORM 行，租户登录查该租户行。
                    var settingScope = string.Equals(mode, ModePlatform, StringComparison.OrdinalIgnoreCase) ? null : tenantId;
                    var resolved = await Api.PostAnonymousAsync<UiLoginSettingDto>(
                        "/api/UiLoginSetting/Resolve",
                        new Dictionary<string, object?> { ["tenantCode"] = settingScope },
                        Http.RequestAborted);
                    if (resolved.Succeeded && resolved.Data is not null)
                    {
                        loginCaptcha = resolved.Data.LoginCaptcha;
                    }
                    else if (bool.TryParse(App.Configuration["Security:LoginCaptcha"], out var configuredCaptcha))
                    {
                        loginCaptcha = configuredCaptcha;
                    }
                }
                catch (Exception captchaEx)
                {
                    // 读配置失败不能把登录挡死，按“要验证码”处理（更安全）
                    logger.LogWarning(captchaEx, "读取登录验证码开关失败，本次按开启处理");
                    loginCaptcha = true;
                }
                if (loginCaptcha)
                {
                    var captchaId = form["captchaId"].ToString();
                    var captchaCode = form["captcha"].ToString();
                    if (string.IsNullOrWhiteSpace(captchaId) || string.IsNullOrWhiteSpace(captchaCode))
                    {
                        return Fail("验证码不能为空，请重新输入。");
                    }

                    var captchaOk = await Api.PostAnonymousAsync<bool>("/api/Captcha/Verify", new CaptchaVerifyRequest
                    {
                        CaptchaId = captchaId,
                        Code = captchaCode.Trim()
                    }, Http.RequestAborted);

                    if (!captchaOk.Succeeded || !captchaOk.Data)
                    {
                        logger.LogInformation("登录验证码校验失败：account={Account} mode={Mode}", account, mode);
                        return Fail("验证码错误或已过期，请重新输入。");
                    }
                }

                var isPlatformUser = string.Equals(mode, ModePlatform, StringComparison.OrdinalIgnoreCase);
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                // 设备标识：同一浏览器（同域名、跨标签页）共用一个 HttpOnly 随机值，随登录请求传给框架接口，
                // 由框架侧保证「一台设备同时只允许登录一个账户」。平台与租户登录共用同一个 Cookie。
                var deviceId = Http.Request.Cookies[options.DeviceCookieName];
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    deviceId = Guid.NewGuid().ToString("N");
                }

                Http.Response.Cookies.Append(options.DeviceCookieName, deviceId, new Microsoft.AspNetCore.Http.CookieOptions
                {
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax,
                    Secure = Http.Request.IsHttps,
                    Path = "/",
                    Expires = DateTimeOffset.UtcNow.AddDays(Math.Max(1, options.DeviceCookieDays))
                });

                // 机器指纹（登录页 device-fp.js 算好填进隐藏域）：屏幕/时区/语言/核数/显卡等与浏览器无关的
                // 机器特征哈希。Cookie 与 UA 都是「按浏览器」隔离的，只有它能跨浏览器认出「同一台电脑」，
                // 「设备单点登录」判的正是这个。取不到（禁用 JS、直接调接口）就退回上面的 Cookie 标识。
                var deviceFp = NormalizeDeviceKey(form["deviceFp"].ToString());

                // 传给框架接口的设备键：有机器指纹就用它，让「同机器换浏览器换账户」也判得出冲突。
                var deviceKey = deviceFp ?? deviceId;

                // 界面会话 id 必须**先**生成再登录：登录接口会把它写进 SYS_ONLINE.UI_SESSIONID，
                // 之后「在线用户」判定某行是否过期时只看这一列（不再看会被下次登录覆盖的设备索引）。
                var sessionId = UiSessionStore.CreateSessionId();

                UiSession? session = null;
                string? token = null;

                if (isPlatformUser)
                {
                    var result = await Api.PostAnonymousAsync<PlatLoginOutDto>("/api/PlatAuth/Login", new PlatLoginDto
                    {
                        Account = account,
                        Password = password,
                        DeviceType = DeviceTypeEnum.Web,
                        DeviceId = deviceKey,
                        UiSessionId = sessionId,
                        Timestamp = timestamp
                    }, Http.RequestAborted);

                    if (!result.Succeeded || result.Data is null)
                    {
                        return Fail(result.Message ?? "平台登录失败。");
                    }

                    token = result.Data.Token;
                    session = new UiSession
                    {
                        Token = result.Data.Token ?? string.Empty,
                        RefreshToken = result.Data.RefreshToken,
                        UserId = result.Data.User?.Id ?? 0,
                        Account = result.Data.User?.UserCode ?? account,
                        DisplayName = result.Data.User?.NickName ?? result.Data.User?.UserName ?? account,
                        TenantId = "PLATFORM",
                        TenantName = "平台",
                        DeviceType = 1,
                        IsPlatformUser = true,
                        IsSuperAdmin = result.Data.IsSuperAdmin,
                        PermissionCodes = result.Data.PermissionCodes ?? new List<string>()
                    };
                }
                else
                {
                    var result = await Api.PostAnonymousAsync<LoginOutDto>("/api/Auth/Login", new LoginDto
                    {
                        Account = account,
                        Password = password,
                        TenantId = tenantId,
                        DeviceType = DeviceTypeEnum.Web,
                        DeviceId = deviceKey,
                        UiSessionId = sessionId,
                        Timestamp = timestamp
                    }, Http.RequestAborted);

                    if (!result.Succeeded || result.Data is null)
                    {
                        return Fail(result.Message ?? "登录失败。");
                    }

                    token = result.Data.Token;
                    session = new UiSession
                    {
                        Token = result.Data.Token ?? string.Empty,
                        RefreshToken = result.Data.RefreshToken,
                        UserId = result.Data.User?.Id ?? 0,
                        Account = result.Data.User?.UserCode ?? account,
                        DisplayName = result.Data.User?.NickName ?? result.Data.User?.UserName ?? account,
                        TenantId = result.Data.Tenant?.Code ?? tenantId,
                        TenantName = result.Data.Tenant?.Name,
                        DeviceType = 1,
                        IsPlatformUser = false,
                        IsSuperAdmin = result.Data.IsSuperAdmin,
                        PermissionCodes = result.Data.PermissionCodes ?? new List<string>()
                    };
                }

                if (session is null || string.IsNullOrWhiteSpace(token))
                {
                    return Fail("登录未返回有效令牌。");
                }

                // 记录访问令牌到期时间（UTC）：界面侧据此在到期前主动续期，
                // 否则只能等过期后第一次请求失败（框架的自动续期只在“已过期”时生效）。
                var tokenMinutes = int.TryParse(App.Configuration["JWTSettings:ExpiredTime"], out var configuredMinutes) ? configuredMinutes : 0;
                session.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(tokenMinutes is > 0 ? tokenMinutes : 10);

                // 拉一次导航树缓存到服务端会话（登录时令牌还没有 Cookie，所以显式带上 Bearer）
                var menuPath = isPlatformUser ? "/api/PlatMenu/MyMenus" : "/api/SysMenu/MyMenus";
                var menus = await Api.PostWithTokenAsync<List<MenuTreeOut>>(menuPath, null, token, Http.RequestAborted);
                if (!menus.Succeeded)
                {
                    logger.LogWarning("拉取导航菜单失败：{Message}", menus.Message);
                }

                session.Menus = menus.Data ?? new List<MenuTreeOut>();

                // 设备级单账号：同一台设备上换账户登录时，把旧账户的界面会话一并作废。
                // 开关在「平台管理 → 平台配置 → 设备单点登录」：关掉后同设备可同时登录平台账号与租户账号，
                // 这里既不删旧会话也不推送下线；读不到开关时按开启处理（保持历史行为）。
                bool deviceSingleLoginEnabled = true;
                try
                {
                    var deviceSwitch = await Api.PostWithTokenAsync<UiDeviceSingleLoginDto>("/api/UiDeviceSingleLogin/Load", null, token, Http.RequestAborted);
                    if (deviceSwitch.Succeeded && deviceSwitch.Data is not null)
                    {
                        deviceSingleLoginEnabled = deviceSwitch.Data.DeviceSingleLogin;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "读取设备单点登录开关失败，按开启处理");
                }

                // 同一台设备上已绑定的界面会话有两把钥匙：本浏览器的 Cookie 标识，以及跨浏览器一致的
                // 机器指纹。任一命中、且不是同一个账户，就把旧会话删掉并推它下线——
                // 这样「Chrome 登录 platadmin、Edge 再登录 tenantadmin」也能互挤（以前只认 Cookie，
                // 换个浏览器就认不出是同一台设备，于是两个账户同时在线）。
                var deviceKeys = new List<string> { deviceId };
                if (!string.IsNullOrWhiteSpace(deviceFp)
                    && !string.Equals(deviceFp, deviceId, StringComparison.Ordinal))
                {
                    deviceKeys.Add(deviceFp);
                }

                if (deviceSingleLoginEnabled)
                {
                    foreach (var boundKey in deviceKeys)
                    {
                        var previousSessionId = await Store.GetDeviceSessionIdAsync(boundKey, Http.RequestAborted);
                        if (string.IsNullOrWhiteSpace(previousSessionId))
                        {
                            continue;
                        }

                        var previousSession = await Store.GetAsync(previousSessionId, Http.RequestAborted);
                        var sameAccount = previousSession is not null
                            && string.Equals(previousSession.TenantId, session.TenantId, StringComparison.OrdinalIgnoreCase)
                            && previousSession.UserId == session.UserId;

                        if (sameAccount)
                        {
                            continue;
                        }

                        // 旧会话立刻从 Redis 删除：旧标签页的 Blazor 电路仍持有这个 sid，
                        // 但它下一次接口调用 / 页面跳转就会因会话不存在而失效。
                        await Store.RemoveAsync(previousSessionId, Http.RequestAborted);

                        try
                        {
                            // 再主动通知旧页面的连接下线（弹窗 + 回登录页），不用等用户点下一个操作
                            var notifier = Http.RequestServices.GetService<InternalSocketNotifier>();
                            if (notifier is not null)
                            {
                                var kicked = await notifier.KickSessionAsync(previousSessionId, "这台设备已登录其他账号，本页即将退出。");
                                if (kicked > 0)
                                {
                                    logger.LogInformation("设备单账号：已通知 {Count} 个旧连接下线（旧会话 {SessionId}，设备键 {DeviceKey}）", kicked, previousSessionId, boundKey);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            // 推送失败不能把登录挡住：旧会话已经删掉，兜底靠 401
                            logger.LogWarning(ex, "设备单账号：通知旧会话下线失败");
                        }
                    }
                }

                // 复用登录时就生成、并已写进在线行 UI_SESSIONID 的那个 sid：
                // 两处必须一致，否则「在线用户」里这条记录永远对不上活着的界面会话。
                await Store.SaveAsync(sessionId, session, Http.RequestAborted);

                // 设备 → 当前会话：浏览器标识与机器指纹都绑到新会话
                //（同账户重复登录也刷新绑定；换账户时上面的旧会话已删除）
                foreach (var boundKey in deviceKeys)
                {
                    await Store.BindDeviceAsync(boundKey, sessionId, Http.RequestAborted);
                }

                // Cookie 里的 claim 组装与「按设备续登」共用同一份实现（见 SignInSessionAsync）
                Http.User = await SignInSessionAsync(Http, options, sessionId, session);

                // 单点登录：开关打开后，新登录把「同一账号的其它界面会话」踢下线（旧界面弹窗 + 5 秒回登录页），
                // 但必须按 sessionId 把本次刚登录的会话排除掉——否则新页面自己也会收到强制下线推送。
                // 开关关闭时不主动推送：本次会话与旧会话各自独立（登录缓存按会话分槽），
                // 旧会话不会被误伤，自然登出/超时即可。
                // 平台身份现在也支持：平台会话的 TenantId 就是 "PLATFORM"，开关读的是平台那一行
                // （UiTenantSettingController 的平台作用域），租户则读各自租户的行。
                try
                {
                    var notifier = Http.RequestServices.GetService<InternalSocketNotifier>();
                    if (notifier is not null && !string.IsNullOrWhiteSpace(session.TenantId))
                    {
                        var singleLogin = await Api.PostWithTokenAsync<UiTenantSettingDto>("/api/UiTenantSetting/Load", null, token, Http.RequestAborted);
                        if (singleLogin.Succeeded && singleLogin.Data?.SingleLogin == true)
                        {
                            var kicked = await notifier.KickOtherSessionsAsync(session.TenantId, session.UserId, sessionId, "账号已在其它设备登录，本页即将退出。" + (isPlatformUser ? "（平台账号单点登录）" : string.Empty));
                            if (kicked > 0)
                            {
                                logger.LogInformation("单点登录：已通知 {Count} 个旧连接下线（{Tenant}/{User}）", kicked, session.TenantId, session.UserId);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 单点登录是增强能力，推送失败不能把登录挡住
                    logger.LogWarning(ex, "单点登录推送失败（不影响登录）");
                }

                var homePath = prefix + (isPlatformUser ? "/plat/home" : "/home");
                return isAjax ? Results.Json(new { succeeded = true, redirect = homePath }) : Results.Redirect(homePath);
            }).DisableAntiforgery().AllowAnonymous();

            // 登出：清服务端会话 + 框架登录缓存/在线表，再清 Cookie
            App.MapPost(prefix + "/api/logout", async (HttpContext Http, UiSessionStore Store, UiApiClient Api) =>
            {
                var sessionId = Http.User.FindFirst(UiClaims.SessionId)?.Value;
                var isPlatformUser = string.Equals(Http.User.FindFirst(UiClaims.IsPlatformUser)?.Value, "true", StringComparison.OrdinalIgnoreCase);
                var logoutLogger = Http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("BaseCore.Admin.Logout");
                var notifier = Http.RequestServices.GetService<InternalSocketNotifier>();

                // 先保存会话与单点登录开关：框架登出会删掉登录缓存，之后再调框架接口就没有身份了
                var logoutSession = await Store.GetAsync(sessionId, Http.RequestAborted);
                var singleLoginEnabled = false;
                if (logoutSession is not null && !string.IsNullOrWhiteSpace(logoutSession.TenantId))
                {
                    try
                    {
                        var setting = await Api.PostAsync<UiTenantSettingDto>("/api/UiTenantSetting/Load", null, Http.RequestAborted);
                        singleLoginEnabled = setting.Succeeded && setting.Data?.SingleLogin == true;
                    }
                    catch (Exception ex)
                    {
                        // 读开关失败只是少推一条通知，不影响登出本身
                        logoutLogger.LogWarning(ex, "登出：读取单点登录开关失败（不影响登出）");
                    }
                }

                if (isPlatformUser)
                {
                    await Api.PostAsync<bool>("/api/PlatAuth/Logout", null, Http.RequestAborted);
                }
                else
                {
                    await Api.PostAsync<bool>("/api/Auth/Logout", null, Http.RequestAborted);
                }

                await Store.RemoveAsync(sessionId, Http.RequestAborted);

                // 同一个界面会话的其它标签页也要立刻知道已经下线（否则旧标签页会一直静默）。
                try
                {
                    if (notifier is not null && !string.IsNullOrWhiteSpace(sessionId))
                    {
                        var kicked = await notifier.KickSessionAsync(sessionId, "该账户已在其它页面退出登录，本页即将退出。");
                        if (kicked > 0)
                        {
                            logoutLogger.LogInformation("登出：已通知 {Count} 个同会话连接下线（{SessionId}）", kicked, sessionId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 推送失败不能把登出挡住：会话已经删掉，兜底靠下一次请求的 401
                    logoutLogger.LogWarning(ex, "登出：通知同会话连接下线失败");
                }

                // 单点登录：登出同样要通知「同一账号的其它浏览器/设备」，否则它们毫无感知地继续使用。
                // 这次保留的是本会话（已经整组踢过），所以按 sessionId 排除即可。
                if (singleLoginEnabled && logoutSession is not null && notifier is not null)
                {
                    try
                    {
                        var kickedOthers = await notifier.KickOtherSessionsAsync(logoutSession.TenantId, logoutSession.UserId, sessionId, "账号已在其它页面退出登录，本页即将退出。");
                        if (kickedOthers > 0)
                        {
                            logoutLogger.LogInformation("登出：单点登录已通知 {Count} 个其它会话下线（{Tenant}/{User}）", kickedOthers, logoutSession.TenantId, logoutSession.UserId);
                        }
                    }
                    catch (Exception ex)
                    {
                        logoutLogger.LogWarning(ex, "登出：通知其它会话下线失败");
                    }
                }

                // 设备索引只在仍指向本次会话时才解绑，避免旧标签页登出把别处刚建立的绑定删掉
                var deviceId = Http.Request.Cookies[options.DeviceCookieName];
                await Store.UnbindDeviceAsync(deviceId, sessionId, Http.RequestAborted);

                await Http.SignOutAsync(UiAuthentication.Scheme);

                return Results.Redirect(prefix + "/login");
            }).DisableAntiforgery();

            return App;
        }

        #endregion
    }
}
