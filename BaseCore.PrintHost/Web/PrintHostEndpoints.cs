using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BaseCore.Shared;

namespace BaseCore.PrintHost.Web;

/// <summary>登录表单提交的请求体。</summary>
public sealed class LoginRequest
{
    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>登录账号（BaseCore 的 <c>LoginDto.Account</c>）。</summary>
    public string? Account { get; set; }

    /// <summary>密码。</summary>
    public string? Password { get; set; }
}

/// <summary>带令牌的请求体（页面把后台直投的会话令牌回传给本服务落 Cookie）。</summary>
public sealed class TokenRequest
{
    /// <summary>访问令牌。</summary>
    public string? Token { get; set; }
}

/// <summary>
/// 独立运行时的页面与 JSON API。
/// </summary>
/// <remarks>
/// <para>打印宿主是薄 UI：数据全在 BaseCore，这里只做代理（见 <see cref="PrintCoreProxy"/>）。</para>
/// <para>
/// 页面用 Blazor 静态 SSR 渲染外壳（<c>/print</c>、<c>/design</c>），列表/预览/打印这类高频交互写在页面里的 JS 里，
/// 只调下面的 <c>/api/print/*</c>；登录页仍然是静态 HTML（<c>Pages/login.html</c>）。
/// </para>
/// </remarks>
public static class PrintHostEndpoints
{
    /// <summary>登录代理使用的 HttpClient 名称。</summary>
    public const string BaseCoreClientName = PrintCoreProxy.ClientName;

    /// <summary>注册登录页（静态 HTML）与 JSON API。</summary>
    /// <remarks>Blazor 页面（<c>/print</c>、<c>/design</c>）由 <c>Program</c> 里的 <c>MapRazorComponent</c> 注册。</remarks>
    public static void MapPrintHostEndpoints(this WebApplication app)
    {
        app.MapGet("/", (IHostEnvironment env, IOptions<PrintHostOptions> options, HttpContext context) =>
            Results.Content(LoadPage(env, "login.html", options.Value, context), "text/html; charset=utf-8"));

        app.MapGet("/login", (IHostEnvironment env, IOptions<PrintHostOptions> options, HttpContext context) =>
            Results.Content(LoadPage(env, "login.html", options.Value, context), "text/html; charset=utf-8"));

        // 列表页（Blazor 组件页 /list）由 Program 里的 MapRazorComponents 注册；这里只留旧地址兼容：
        // 统一入口前列表页的地址是 /print（子应用下等于 /print/print），老书签/收藏跳回 /print/list。
        app.MapGet("/print", (HttpContext context) =>
            Results.Redirect(ListPath(context) + context.Request.QueryString, permanent: false));

        app.MapGet("/health", () => Results.Json(new { ok = true, service = "BaseCore.PrintHost", time = DateTimeOffset.Now }));

        app.MapPost("/api/login", LoginAsync);
        app.MapPost("/api/session", SessionAsync);
        app.MapPost("/api/logout", LogoutAsync);

        // 打印模板（列表 / 保存 / 删除 / 取整份负载 / 导出 .rtpf）
        app.MapGet("/api/print/templates", ListTemplatesAsync);
        app.MapPost("/api/print/templates/save", SaveTemplateAsync);
        app.MapPost("/api/print/templates/delete", DeleteTemplatesAsync);
        app.MapPost("/api/print/templates/copy", CopyTemplateAsync);
        app.MapPost("/api/print/cpcl/test", CpclTestAsync);
        app.MapPost("/api/print/templates/payload", TemplatePayloadAsync);
        app.MapGet("/api/print/templates/export", ExportTemplateAsync);

        // 打印任务（发起 / 列表 / 待打印 / 认领 / 完成 / 取消）
        app.MapPost("/api/print/invoke", InvokeAsync);
        app.MapPost("/api/print/invoke-batch", InvokeBatchAsync);
        app.MapGet("/api/print/tasks", ListTasksAsync);
        app.MapGet("/api/print/tasks/pending", PendingTasksAsync);
        app.MapPost("/api/print/tasks/claim", ClaimTaskAsync);
        app.MapPost("/api/print/tasks/complete", CompleteTaskAsync);
        app.MapPost("/api/print/tasks/cancel", CancelTaskAsync);

        // 打印日志（列表 / 前端回填「打印」「预览」这类只在浏览器里发生的动作）
        app.MapGet("/api/print/logs", ListLogsAsync);
        app.MapPost("/api/print/logs/write", WriteLogAsync);

        // 条码/二维码：由宿主带着会话令牌去 BaseCore 取 SVG，页面用同源 <img src> 引用
        app.MapGet("/api/print/barcode", BarcodeAsync);

        // 页面外壳需要的运行参数（BaseCore 地址、轮询间隔、当前身份、打印预览开关）
        app.MapGet("/api/print/info", InfoAsync);

        // 平台身份的「数据租户」选择（页头下拉）：候选列表 + 切换
        app.MapGet("/api/print/tenants", ListWorkTenantsAsync);
        app.MapPost("/api/print/work-tenant", SwitchWorkTenantAsync);
    }

    /// <summary>登录：服务端代理调用 BaseCore 的 <c>/api/auth/login</c>，拿到令牌后写加密 Cookie。</summary>
    private static async Task<IResult> LoginAsync(
        HttpContext context,
        LoginRequest request,
        IHttpClientFactory httpClientFactory,
        IOptions<PrintHostOptions> options,
        PrintHostJwtValidator validator,
        PrintHostTokenCookie cookie,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("BaseCore.PrintHost.Login");

        var tenantId = (request.TenantId ?? string.Empty).Trim();
        var account = (request.Account ?? string.Empty).Trim();
        var password = request.Password ?? string.Empty;

        if (tenantId.Length == 0 || account.Length == 0 || password.Length == 0)
        {
            return Results.Json(new { ok = false, message = "租户编码、账号、密码都不能为空！" });
        }

        var baseUrl = ResolveBaseCoreUrl(options.Value);
        var url = baseUrl + "/api/auth/login";

        // 字段名以 BaseCore 的 LoginDto 为准：Account / Password / TenantId / DeviceType（1=Web）/ Timestamp（毫秒）
        var payload = new
        {
            tenantId,
            account,
            password,
            deviceType = 1,
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        string body;
        int statusCode;
        try
        {
            var client = httpClientFactory.CreateClient(BaseCoreClientName);
            using var response = await client.PostAsJsonAsync(url, payload, cancellationToken);
            statusCode = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "调用 BaseCore 登录接口失败：{Url}", url);
            return Results.Json(new { ok = false, message = $"无法连接 BaseCore 登录接口（{url}）：{ex.Message}" });
        }

        var (token, message) = ParseLoginResponse(statusCode, body);
        if (string.IsNullOrWhiteSpace(token))
        {
            return Results.Json(new
            {
                ok = false,
                message = string.IsNullOrWhiteSpace(message) ? "登录失败，请检查租户编码、账号与密码。" : message
            });
        }

        var (valid, principal, error) = validator.Validate(token);
        if (!valid || principal is null)
        {
            return Results.Json(new { ok = false, message = error ?? "登录返回的令牌校验失败。" });
        }

        var identity = PrintHostIdentity.Create(principal, token);
        context.Items[PrintHostIdentity.ItemKey] = identity;
        cookie.Write(context, token, PrintHostIdentity.ExpiryUtc(principal));

        logger.LogInformation("登录成功：租户 {TenantId}，账号 {Account}", identity.TenantId, account);

        return Results.Json(new
        {
            ok = true,
            message = "登录成功",
            redirect = ListPath(context),
            tenantId = identity.TenantId,
            userName = identity.UserName
        });
    }

    /// <summary>
    /// 用会话令牌建立会话（<c>/print#Token=</c>、<c>?token=</c> 与后台承载页直投的令牌都走这里）。
    /// </summary>
    /// <remarks>
    /// 验签只说明「令牌是本系统签发的、还没过期」。后台退出登录只删 BaseCore 的登录缓存，
    /// 令牌签名依旧有效，所以这里必须再回问一次 BaseCore（<c>POST /api/Auth/Session</c>），
    /// 否则「后台点了退出、回到打印页刷新」还是能进。
    /// </remarks>
    private static async Task<IResult> SessionAsync(
        HttpContext context,
        TokenRequest request,
        PrintHostJwtValidator validator,
        PrintHostTokenCookie cookie,
        IHttpClientFactory httpClientFactory,
        IOptions<PrintHostOptions> options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var requested = PrintHostJwtValidator.Normalize(request.Token);
        var token = requested.Length > 0 ? requested : PrintHostJwtValidator.Normalize(cookie.Read(context));

        var (valid, principal, error) = validator.Validate(token);
        if (!valid || principal is null)
        {
            cookie.Clear(context);
            return Results.Json(new
            {
                ok = false,
                loggedOut = true,
                message = error ?? "访问令牌无效，请重新登录。"
            });
        }

        var (alive, sessionMessage) = await PrintHostSessionCheck.CheckAsync(
            httpClientFactory, options.Value, token, loggerFactory.CreateLogger(typeof(PrintHostSessionCheck)), cancellationToken);
        if (!alive)
        {
            cookie.Clear(context);
            return Results.Json(new { ok = false, loggedOut = true, message = sessionMessage });
        }

        cookie.Write(context, token, PrintHostIdentity.ExpiryUtc(principal));

        var identity = PrintHostIdentity.Create(principal, token);
        return Results.Json(new
        {
            ok = true,
            tenantId = identity.TenantId,
            userName = identity.UserName,
            redirect = ListPath(context)
        });
    }

    /// <summary>
    /// 退出登录：先通知 BaseCore 注销（清登录缓存、把在线记录置离线），再清本站 Cookie。
    /// </summary>
    /// <remarks>
    /// 以前这里只 <c>cookie.Clear</c>，所以打印服务退出后 BaseCore 那边「在线用户」还留着一条记录
    /// （没有设备标识、没有界面会话，清理任务要等登录缓存 7 天过期才收），令牌也仍然有效。
    /// 这条路径在 <see cref="PrintHostAuthMiddleware.IsAnonymousPath"/> 白名单里，拿不到 identity，
    /// 令牌只能从加密 Cookie 里读出来显式转发。
    /// </remarks>
    private static async Task<IResult> LogoutAsync(
        HttpContext context,
        PrintHostTokenCookie cookie,
        PrintCoreProxy proxy,
        PrintHostJwtValidator validator,
        IOptions<PrintHostOptions> options,
        CancellationToken cancellationToken)
    {
        var token = cookie.Read(context);
        var isPlatformUser = false;
        if (!string.IsNullOrWhiteSpace(token))
        {
            var path = "/api/Auth/Logout";
            var validation = validator.Validate(token);
            if (validation.Ok && PrintHostJwtValidator.IsPlatformUser(validation.Principal))
            {
                path = "/api/PlatAuth/Logout";
                isPlatformUser = true;
            }

            // 通知失败也要把本地 Cookie 清掉：否则用户以为没退出去；BaseCore 侧下次清理会兜底。
            await proxy.PostWithTokenAsync(context, path, new { }, token, cancellationToken);
        }

        cookie.Clear(context);
        // 平台管理员的工作租户也要随登录态一起清掉，换账号后不能沿用上一个人的租户范围
        context.Response.Cookies.Delete(PrintCoreProxy.WorkTenantCookieName, new CookieOptions { Path = "/" });

        // 登录入口是统一的（BaseCore 后台），退出也只能退在那边：上面这两步只清了本服务的会话，
        // 后台的 Cookie 与界面会话还在，留在应用的登录页会被「应用编码直进」立刻签回来。
        // 所以把浏览器领回后台的 GET /admin/logout——它会退掉统一会话，再停在统一登录页
        // （带 ?app=printhost，重新登录后还是回到打印服务主页）。
        // 地址按「用户是从哪个途径进来的」算（2026-11-28）：同源时给站内相对路径 /admin/logout，
        // 只有配置真的指向另一个域名时才用配置的绝对地址。以前这里直接拼配置里的 BaseCoreBaseUrl，
        // 部署侧写的是 http://127.0.0.1:8888，于是从域名/局域网地址进来的人一退出就落到了本机回环地址。
        //
        // &plat=1（2026-11-28 修「平台管理员退出后落到租户登录页」）：上面的 PlatAuth/Auth Logout 已经把
        // 统一会话删掉了（登录缓存与界面会话都没了），等浏览器导航到 /admin/logout 时身份已经读不出来，
        // 那边只能按「未认证」退回租户登录页。平台身份只有这里还知道（令牌还没释放），所以显式带过去；
        // 租户用户不带，仍按默认落 /admin/login。
        var redirect = BrowserBaseCoreUrl(context, options.Value)
            + "/admin/logout?app=printhost"
            + (isPlatformUser ? "&plat=1" : string.Empty);
        return Results.Json(new { ok = true, message = "已退出登录", redirect });
    }

    /// <summary>打印模板列表（关键字 + 分类 + 分页）。</summary>
    private static async Task<IResult> ListTemplatesAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        string? keyword,
        string? category,
        int? templateType,
        int? pageIndex,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/SysPrintTemplate/List", new
        {
            keyword = keyword ?? string.Empty,
            category = category ?? string.Empty,
            // null = 全部类型；值由列表页的「类型」下拉给（0 网页打印 / 1 蓝牙打印）
            templateType,
            pageIndex = pageIndex is > 0 ? pageIndex.Value : 1,
            pageSize = pageSize is > 0 and <= 200 ? pageSize.Value : 20
        }, cancellationToken);

        return result.Ok
            ? Results.Json(new { ok = true, page = result.Data, keyword = keyword ?? string.Empty })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>保存（新增/更新）模板：整份 .rtpf 正文随表单提交，服务端会把它落到文件服务。</summary>
    private static async Task<IResult> SaveTemplateAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        IOptions<PrintHostOptions> options,
        CancellationToken cancellationToken)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var savePath = ResolveSavePath(body);
        // 平台身份没选数据租户时，新增模板会被记到 PLATFORM 名下（各租户列表都看不到）——直接挡掉，
        // 并告诉用户去哪里选。更新不受限：更新沿用的是库里那一行的租户。
        var workTenant = PrintCoreProxy.ResolveWorkTenant(context).Trim();
        var platformCode = (options.Value.PlatformTenantCode ?? PrintHostOptions.DefaultPlatformTenantCode).Trim();
        if (savePath == "/api/SysPrintTemplate/Add"
            && identity.CrossTenant
            && (workTenant.Length == 0 || string.Equals(workTenant, platformCode, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Json(
                new
                {
                    ok = false,
                    message = "平台身份新增打印模板前，请先在页头右上角选择「数据租户」：不选会记到平台自身（PLATFORM），各租户的模板列表都看不到。"
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await proxy.PostAsync(context, savePath, body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, data = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>删除模板（软删 + 删模板文件）。</summary>
    private static async Task<IResult> DeleteTemplatesAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/SysPrintTemplate/Dels", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, message = "删除成功" })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>复制模板：把 body（{ code } 或 { id }）转给 BaseCore，新编码由服务端生成。</summary>
    private static async Task<IResult> CopyTemplateAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/SysPrintTemplate/Copy", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, data = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>
    /// CPCL 指令测试：指令由浏览器 <c>cpcl.js</c> 生成，这里只把结果转给 BaseCore 留档到文件管理。
    /// </summary>
    private static async Task<IResult> CpclTestAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/UiPrintCpcl/Test", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, file = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>按编码取整份模板（含 .rtpf 正文与参数定义），预览/打印前调用。</summary>
    private static async Task<IResult> TemplatePayloadAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/SysPrintTemplate/ByCode", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, template = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>导出 .rtpf（把正文直接当文件下载，便于拷到别的环境）。</summary>
    private static async Task<IResult> ExportTemplateAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        string? code,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/SysPrintTemplate/ByCode", new { code = code ?? string.Empty }, cancellationToken);
        if (!result.Ok || result.Data.ValueKind != JsonValueKind.Object)
        {
            return Results.Json(new { ok = false, message = result.Message ?? "模板不存在。" }, statusCode: NormalizeStatus(result.StatusCode));
        }

        var content = result.Data.TryGetProperty("content", out var node) && node.ValueKind == JsonValueKind.String
            ? node.GetString() ?? "{}"
            : "{}";

        return Results.File(
            Encoding.UTF8.GetBytes(content),
            "application/json; charset=utf-8",
            $"{SanitizeFileName(code)}.rtpf");
    }

    /// <summary>发起一次打印（外部系统也可以用 BaseCore 的 <c>/api/PrintJob/Invoke</c> 直接发）。</summary>
    private static async Task<IResult> InvokeAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/Invoke", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, task = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>批量发起打印（多模板 / 一个模板多组数据；外部系统也可以直接用 BaseCore 的 <c>/api/PrintJob/InvokeBatch</c>）。</summary>
    /// <remarks>
    /// 一个数据组在 BaseCore 侧落成一条待打印任务，本页面照常轮询 <c>/api/print/tasks/pending</c> 逐条认领，
    /// 所以这里只做转发，不在打印服务里再拼一份「多份合并出纸」的逻辑（浏览器打印必须由人逐份确认）。
    /// </remarks>
    private static async Task<IResult> InvokeBatchAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/InvokeBatch", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, result = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>打印任务列表（按状态/模板/关键字筛选 + 分页）。</summary>
    private static async Task<IResult> ListTasksAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        int? status,
        string? templateCode,
        string? keyword,
        int? pageIndex,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/List", new
        {
            status,
            templateCode = templateCode ?? string.Empty,
            keyword = keyword ?? string.Empty,
            pageIndex = pageIndex is > 0 ? pageIndex.Value : 1,
            pageSize = pageSize is > 0 and <= 200 ? pageSize.Value : 20
        }, cancellationToken);

        return result.Ok
            ? Results.Json(new { ok = true, page = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>待打印任务（状态 = 待打印 0，按时间升序），打印终端轮询它。</summary>
    private static async Task<IResult> PendingTasksAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        int? take,
        CancellationToken cancellationToken)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/Pending", new { }, cancellationToken);

        return result.Ok
            ? Results.Json(new { ok = true, tasks = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>认领任务（条件更新，抢不到返回 ok=false）。</summary>
    private static async Task<IResult> ClaimTaskAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/Claim", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true, task = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>回写打印结果。</summary>
    private static async Task<IResult> CompleteTaskAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/Complete", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>取消任务（只允许待打印/已认领）。</summary>
    private static async Task<IResult> CancelTaskAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintJob/Cancel", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>打印日志列表（按模板编码/动作/关键字筛选 + 分页）。</summary>
    private static async Task<IResult> ListLogsAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        string? templateCode,
        string? action,
        string? keyword,
        int? pageIndex,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintLog/List", new
        {
            templateCode = templateCode ?? string.Empty,
            action = action ?? string.Empty,
            keyword = keyword ?? string.Empty,
            pageIndex = pageIndex is > 0 ? pageIndex.Value : 1,
            pageSize = pageSize is > 0 and <= 200 ? pageSize.Value : 20
        }, cancellationToken);

        return result.Ok
            ? Results.Json(new { ok = true, page = result.Data })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>回填一条打印动作日志（「打印」「预览」只发生在浏览器里，服务端看不到）。</summary>
    private static async Task<IResult> WriteLogAsync(
        HttpContext context,
        JsonElement body,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        var result = await proxy.PostAsync(context, "/api/PrintLog/Write", body, cancellationToken);
        return result.Ok
            ? Results.Json(new { ok = true })
            : Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
    }

    /// <summary>
    /// 条码 / 二维码出图：透传 BaseCore 的 <c>/api/PrintBarcode/Svg</c>。
    /// </summary>
    /// <remarks>
    /// 页面里的 <c>&lt;img src="/api/print/barcode?..."&gt;</c> 发不出 Authorization 头，
    /// 也不能跨站去取 5199 的图，所以由宿主带着会话令牌转一次。
    /// </remarks>
    private static async Task<IResult> BarcodeAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        string? kind,
        string? content,
        int? scale,
        int? height,
        int? margin,
        string? foreground,
        string? background,
        CancellationToken cancellationToken)
    {
        if (PrintHostIdentity.From(context) is null)
        {
            return Unauthorized();
        }

        if (string.IsNullOrEmpty(content))
        {
            return Results.Json(new { ok = false, message = "缺少条码内容。" }, statusCode: StatusCodes.Status400BadRequest);
        }

        // BaseCore 侧的条码接口按仓库约定只有 POST + 请求体，返回统一结果信封里的 { svg }，
        // 这里把查询串还原成请求体转过去，再把 svg 文本以图片内容类型回给 <img>。
        var payload = new
        {
            kind = string.IsNullOrWhiteSpace(kind) ? "qr" : kind,
            content,
            scale = scale is > 0 and <= 32 ? scale.Value : 4,
            height = height is > 0 and <= 600 ? height.Value : 80,
            margin = margin is >= 0 and <= 32 ? margin.Value : 2,
            // 模板里配了颜色就透传，留空交给 BaseCore 用黑白默认值
            foreground = string.IsNullOrWhiteSpace(foreground) ? null : foreground!.Trim(),
            background = string.IsNullOrWhiteSpace(background) ? null : background!.Trim()
        };

        var result = await proxy.PostAsync(context, "/api/PrintBarcode/Svg", payload, cancellationToken);
        if (!result.Ok)
        {
            return Results.Json(new { ok = false, message = result.Message },
                statusCode: NormalizeStatus(result.StatusCode));
        }

        var svg = result.Data.ValueKind == JsonValueKind.Object
                  && result.Data.TryGetProperty("svg", out var svgElement)
            ? svgElement.GetString()
            : result.Data.ValueKind == JsonValueKind.String ? result.Data.GetString() : null;

        if (string.IsNullOrEmpty(svg))
        {
            return Results.Json(new { ok = false, message = "条码渲染没有返回内容。" },
                statusCode: StatusCodes.Status502BadGateway);
        }

        // 图按内容确定，同一份模板翻页/重排会重复请求，给浏览器一点缓存
        context.Response.Headers.CacheControl = "private, max-age=600";
        return Results.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml; charset=utf-8");
    }

    /// <summary>页面外壳参数：当前身份 + BaseCore 地址 + 轮询间隔 + 「打印预览」开关。</summary>
    /// <remarks>
    /// 打印预览开关存在 BaseCore 的 SYS_CONFIG（<c>sys.printPreview</c>，租户行 → 平台行 → 默认开启），
    /// 打印宿主不连库，所以这里代理 <c>POST /api/UiPrintSetting/Load</c> 读一次。
    /// 读不到（BaseCore 不可达、该账号没有读权限）一律按「开启」处理——宁可多弹一次预览，
    /// 也不要静默地把纸直接打出来。
    /// </remarks>
    private static async Task<IResult> InfoAsync(
        HttpContext context,
        IOptions<PrintHostOptions> options,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var previewEnabled = true;
        var setting = await proxy.PostAsync(context, "/api/UiPrintSetting/Load", new { }, cancellationToken);
        if (setting.Ok && setting.Data.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in setting.Data.EnumerateObject())
            {
                if (string.Equals(property.Name, "printPreview", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    previewEnabled = property.Value.GetBoolean();
                    break;
                }
            }
        }

        return Results.Json(new
        {
            ok = true,
            tenantId = identity.TenantId,
            // 平台管理员在打印服务里实际操作的租户（模板查询/保存都收窄到它），前端要显式展示，避免误以为在看平台数据
            workTenant = PrintCoreProxy.ResolveWorkTenant(context),
            userName = identity.UserName,
            crossTenant = identity.CrossTenant,
            baseUrl = BrowserBaseCoreUrl(context, options.Value),
            pollSeconds = options.Value.PollSeconds is > 0 and <= 300 ? options.Value.PollSeconds : 5,
            pendingBatchSize = options.Value.PendingBatchSize is > 0 and <= 100 ? options.Value.PendingBatchSize : 20,
            // false = 不弹预览界面，取到模板正文后直接调起浏览器打印（见 print-page.js 的 renderAndMaybePrint）
            previewEnabled
        });
    }

    /// <summary>
    /// 平台身份可以操作的数据租户清单（页头下拉的候选）。
    /// </summary>
    /// <remarks>
    /// 平台令牌的租户是 PLATFORM，打印模板按租户隔离：平台管理员不指定数据租户时，新增的模板会记到
    /// PLATFORM 名下，任何租户的模板列表里都看不到（等于把配置写丢）。所以平台身份必须能选定一个具体租户。
    /// 租户身份没有可选项，直接回空列表（前端据此隐藏下拉）。
    /// </remarks>
    private static async Task<IResult> ListWorkTenantsAsync(
        HttpContext context,
        PrintCoreProxy proxy,
        CancellationToken cancellationToken)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var workTenant = PrintCoreProxy.ResolveWorkTenant(context);
        if (!identity.IsPlatformUser)
        {
            return Results.Json(new { ok = true, items = Array.Empty<object>(), workTenant });
        }

        var result = await proxy.PostAsync(
            context, "/api/PlatTenant/List", new { pageIndex = 1, pageSize = 200 }, cancellationToken);
        if (!result.Ok)
        {
            return Results.Json(new { ok = false, message = result.Message }, statusCode: NormalizeStatus(result.StatusCode));
        }

        var items = new List<object>();
        foreach (var rows in EnumeratePagedRows(result.Data))
        {
            var code = ReadString(rows, "code");
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            items.Add(new { code, name = ReadString(rows, "name") });
        }

        return Results.Json(new { ok = true, items, workTenant });
    }

    /// <summary>
    /// 平台身份切换「数据租户」：写 <c>bc_printhost_tenant</c> Cookie（空值 = 全部租户，只读浏览）。
    /// </summary>
    /// <remarks>
    /// 之后每次代理请求都由 <see cref="PrintCoreProxy.ResolveWorkTenant"/> 读这个 Cookie 并带
    /// <c>X-Print-Tenant</c> 给 BaseCore，列表/新增/复制/删除/设计全部收窄到该租户。
    /// </remarks>
    private static IResult SwitchWorkTenantAsync(HttpContext context, JsonElement body)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        if (!identity.IsPlatformUser)
        {
            return Results.Json(
                new { ok = false, message = "只有平台身份需要选择数据租户：租户账号的数据就是本租户。" },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var tenantId = body.ValueKind == JsonValueKind.Object ? ReadString(body, "tenantId").Trim() : string.Empty;
        if (tenantId.Length == 0)
        {
            context.Response.Cookies.Delete(PrintCoreProxy.WorkTenantCookieName, new CookieOptions { Path = "/" });
            return Results.Json(new
            {
                ok = true,
                workTenant = string.Empty,
                message = "已切回「全部租户」：只能浏览，新增模板会被拒绝。"
            });
        }

        if (tenantId.Length > 50)
        {
            return Results.Json(new { ok = false, message = "租户编码过长！" }, statusCode: StatusCodes.Status400BadRequest);
        }

        context.Response.Cookies.Append(PrintCoreProxy.WorkTenantCookieName, tenantId, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Expires = DateTimeOffset.Now.AddDays(7)
        });

        return Results.Json(new { ok = true, workTenant = tenantId });
    }

    /// <summary>取分页结果里的行集合：<c>PagedRes</c> 序列化后是 <c>{ datas: [...] }</c>，这里兼容几种写法。</summary>
    private static IEnumerable<JsonElement> EnumeratePagedRows(JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in data.EnumerateArray())
            {
                yield return row;
            }

            yield break;
        }

        if (data.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var name in new[] { "datas", "data", "items" })
        {
            if (!data.TryGetProperty(name, out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var row in rows.EnumerateArray())
            {
                yield return row;
            }

            yield break;
        }
    }

    /// <summary>按属性名（忽略大小写）取字符串值；取不到返回空串。</summary>
    private static string ReadString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (var item in element.EnumerateObject())
        {
            if (!string.Equals(item.Name, property, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return item.Value.ValueKind switch
            {
                JsonValueKind.String => item.Value.GetString() ?? string.Empty,
                JsonValueKind.Number => item.Value.ToString(),
                _ => string.Empty
            };
        }

        return string.Empty;
    }

    private static IResult Unauthorized() =>
        Results.Json(new { ok = false, message = "未登录或登录已过期，请刷新页面重新登录。" }, statusCode: StatusCodes.Status401Unauthorized);

    private static int NormalizeStatus(int statusCode) => statusCode is >= 400 and <= 599 ? statusCode : 400;

    /// <summary>
    /// 新增/更新分流：正文里带非空 <c>id</c> 就是更新，否则新增。
    /// </summary>
    /// <remarks>Id 是雪花 decimal，JS 侧一律用字符串传（避免 19 位整数丢精度），BaseCore 的 DTO 上开了 AllowReadingFromString。</remarks>
    private static string ResolveSavePath(JsonElement body)
    {
        const string add = "/api/SysPrintTemplate/Add";
        const string upd = "/api/SysPrintTemplate/Upd";

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("id", out var id))
        {
            return add;
        }

        return id.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(id.GetString()) ? add : upd,
            JsonValueKind.Number => id.TryGetDecimal(out var value) && value > 0 ? upd : add,
            JsonValueKind.Null => add,
            _ => add
        };
    }

    private static string SanitizeFileName(string? name)
    {
        var text = string.IsNullOrWhiteSpace(name) ? "template" : name.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            text = text.Replace(invalid, '_');
        }

        return text;
    }

    private static string ResolveBaseCoreUrl(PrintHostOptions options)
    {
        var url = (options.BaseCoreBaseUrl ?? string.Empty).Trim();
        return url.Length == 0 ? "http://127.0.0.1:5199" : url.TrimEnd('/');
    }

    private static (string? Token, string? Message) ParseLoginResponse(int statusCode, string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, $"登录接口返回空响应（HTTP {statusCode}）。");
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, $"登录接口返回格式无法识别（HTTP {statusCode}）。");
            }

            var data = TryGetProperty(root, "data");
            var token = TryGetString(data, "token")
                        ?? TryGetString(root, "token")
                        ?? TryGetString(data, "accessToken")
                        ?? TryGetString(root, "accessToken");

            var message = TryGetString(root, "message") ?? TryGetString(root, "msg");

            if (string.IsNullOrWhiteSpace(token) && string.IsNullOrWhiteSpace(message))
            {
                message = statusCode is >= 200 and < 300
                    ? "登录接口未返回令牌，请确认账号状态与租户编码。"
                    : $"登录失败（HTTP {statusCode}）。";
            }

            return (token, message);
        }
        catch (JsonException)
        {
            return (null, $"登录接口返回的不是 JSON（HTTP {statusCode}）。");
        }
    }

    private static JsonElement? TryGetProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? TryGetString(JsonElement? element, string name)
    {
        if (element is null)
        {
            return null;
        }

        var value = TryGetProperty(element.Value, name);
        return value is { ValueKind: JsonValueKind.String } ? value.Value.GetString() : null;
    }

    /// <summary>
    /// 登录/建会话后要跳的列表页地址：固定形态是 <c>{PathBase}/list</c>。
    /// 独立运行 PathBase=/print 时得到 /print/list；IIS 子应用同样；显式根挂载时得到 /list。
    /// </summary>
    private static string ListPath(HttpContext context) => $"{context.Request.PathBase}/list";

    /// <summary>
    /// 读 <c>Pages/&lt;file&gt;</c>，并把 <c>{{BASECORE_BASE_URL}}</c> 换成浏览器能用的 BaseCore 地址。
    /// </summary>
    /// <remarks>
    /// 这里必须按「浏览器从哪个地址进来」算，不能用配置原值：配置里的 <c>BaseCoreBaseUrl</c> 是给服务端
    /// 进程内调用（登录代理、会话校验）用的绝对地址，部署侧通常写 <c>http://127.0.0.1:8888</c>。
    /// 原样塞进页面后，用户从域名/局域网地址进来，点「登录」或「退出」就被浏览器带去本机回环地址。
    /// </remarks>
    internal static string LoadPage(IHostEnvironment environment, string fileName, PrintHostOptions options, HttpContext context)
    {
        var root = environment.ContentRootPath ?? AppContext.BaseDirectory;
        var path = Path.Combine(root, "Pages", fileName);

        if (!File.Exists(path))
        {
            return $"<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\" /><title>页面缺失</title></head>" +
                   $"<body style=\"font-family:system-ui,'Microsoft YaHei',sans-serif;padding:48px\">" +
                   $"<h2>页面文件缺失</h2><p>找不到 <code>Pages/{fileName}</code>（查找路径：{path}）。</p></body></html>";
        }

        var html = File.ReadAllText(path, Encoding.UTF8);
        return html.Replace("{{BASECORE_BASE_URL}}", BrowserBaseCoreUrl(context, options), StringComparison.Ordinal);
    }

    /// <summary>
    /// 发给浏览器的 BaseCore 站点基地址（可能是空串 = 当前站点根）：同源相对优先，回环配置不往浏览器送。
    /// </summary>
    /// <remarks>
    /// 判定逻辑在 <see cref="SideHostPaths.BrowserBase"/>，与 JobHost / ReportHost 共用一份：
    /// 配置 origin 与当前请求同源、或配置写的是本机回环而请求不是，都返回站内根路径；
    /// 只有配置真的指向另一个域名（打印服务独占一个地址、BaseCore 在别处）时才用配置的绝对地址。
    /// <para>
    /// <c>PrintHost:BrowserBaseUrl</c> 是部署侧逃生口：打印服务拆成独立端口/独立域名对外、请求里读不出主应用站点时写死它，
    /// 留空则完全按请求现算（同站子应用、反代前缀都不用配）。
    /// </para>
    /// </remarks>
    private static string BrowserBaseCoreUrl(HttpContext context, PrintHostOptions options)
        => SideHostPaths.BrowserBase(
            options.BaseCoreBaseUrl,
            DefaultBaseCoreUrl,
            context.Request.Scheme,
            context.Request.Host.Value,
            context.Request.PathBase.Value,
            options.BrowserBaseUrl);

    /// <summary>配置没写 BaseCore 地址时的兜底（独立开发形态）。</summary>
    private const string DefaultBaseCoreUrl = "http://127.0.0.1:5199";
}
