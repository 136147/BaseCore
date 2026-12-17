using System.Globalization;
using System.Text;
using System.Text.Json;
using BaseCore.JobHost.Data;
using BaseCore.JobHost.Jobs;
using BaseCore.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Web;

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

/// <summary>带令牌的请求体（票据兑换完成后由页面回传令牌）。</summary>
public sealed class TokenRequest
{
    /// <summary>访问令牌。</summary>
    public string? Token { get; set; }
}

/// <summary>带任务 Id 的请求体（Id 用字符串传，避免 JS 大整数精度丢失）。</summary>
public sealed class JobIdRequest
{
    /// <summary>任务 Id 字符串。</summary>
    public string? Id { get; set; }

    /// <summary>启用/停用（空表示取反）。</summary>
    public bool? Enabled { get; set; }
}

/// <summary>
/// 独立运行时的页面与 JSON API。
/// </summary>
/// <remarks>
/// 所有接口都按「当前租户」过滤；平台身份（<c>IsPlatformUser=true</c>）或租户为 PLATFORM 时可看全部租户。
/// </remarks>
public static class JobHostEndpoints
{
    /// <summary>登录代理使用的 HttpClient 名称。</summary>
    public const string BaseCoreClientName = "basecore";

    /// <summary>注册页面与接口。</summary>
    public static void MapJobHostEndpoints(this WebApplication app)
    {
        app.MapGet("/", (IHostEnvironment env, IOptions<JobHostOptions> options, HttpContext context) =>
            Results.Content(LoadPage(env, "login.html", options.Value, context), "text/html; charset=utf-8"));

        app.MapGet("/login", (IHostEnvironment env, IOptions<JobHostOptions> options, HttpContext context) =>
            Results.Content(LoadPage(env, "login.html", options.Value, context), "text/html; charset=utf-8"));

        app.MapGet("/jobs", (IHostEnvironment env, IOptions<JobHostOptions> options, HttpContext context) =>
            Results.Content(LoadPage(env, "jobs.html", options.Value, context), "text/html; charset=utf-8"));

        app.MapGet("/health", () => Results.Json(new { ok = true, service = "BaseCore.JobHost", time = DateTimeOffset.Now }));

        app.MapPost("/api/login", LoginAsync);
        app.MapPost("/api/session", SessionAsync);
        app.MapPost("/api/logout", Logout);

        app.MapGet("/api/jobs", ListJobsAsync);
        app.MapPost("/api/jobs/save", SaveJobAsync);
        app.MapPost("/api/jobs/delete", DeleteJobAsync);
        app.MapPost("/api/jobs/toggle", ToggleJobAsync);
        app.MapPost("/api/jobs/run", RunJobAsync);
        app.MapGet("/api/jobs/logs", LogsAsync);
    }

    /// <summary>登录：服务端代理调用 BaseCore 的 <c>/api/auth/login</c>，拿到令牌后写加密 Cookie。</summary>
    private static async Task<IResult> LoginAsync(
        HttpContext context,
        LoginRequest request,
        IHttpClientFactory httpClientFactory,
        IOptions<JobHostOptions> options,
        JobHostJwtValidator validator,
        JobHostTokenCookie cookie,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("BaseCore.JobHost.Login");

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

        var identity = JobHostIdentity.Create(principal, token);
        context.Items[JobHostIdentity.ItemKey] = identity;
        cookie.Write(context, token, JobHostIdentity.ExpiryUtc(principal));

        logger.LogInformation("登录成功：租户 {TenantId}，账号 {Account}", identity.TenantId, account);

        return Results.Json(new
        {
            ok = true,
            message = "登录成功",
            redirect = JobsPath(context),
            tenantId = identity.TenantId,
            userName = identity.UserName
        });
    }

    /// <summary>
    /// 用令牌建立会话（<c>/jobs?token=</c> 与 BaseCore 外部应用票据兑换后都走这里），
    /// 同时是「当前会话还在不在」的探针：请求体里不给令牌时回落到加密 Cookie。
    /// </summary>
    /// <remarks>
    /// 两个职责合并是有意的：页面刷新时只剩 Cookie（sessionStorage 可能已经被清），
    /// 它就发一个空对象过来问「我还登录着吗」，服务端自己从 Cookie 取令牌。
    /// 只看本地验签是不够的——后台退出登录后令牌依旧签名有效，所以还要回问一次 BaseCore，
    /// 详见 <see cref="JobHostSessionCheck"/>。
    /// </remarks>
    private static async Task<IResult> SessionAsync(
        HttpContext context,
        TokenRequest request,
        JobHostJwtValidator validator,
        JobHostTokenCookie cookie,
        IHttpClientFactory httpClientFactory,
        IOptions<JobHostOptions> options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var token = JobHostJwtValidator.Normalize(request.Token);
        if (token.Length == 0)
        {
            token = JobHostJwtValidator.Normalize(cookie.Read(context));
        }

        var (valid, principal, error) = validator.Validate(token);
        if (!valid || principal is null)
        {
            // 令牌坏了/过期了：留着这条 Cookie 只会让页面每次刷新都白试一遍
            cookie.Clear(context);
            return Results.Json(new
            {
                ok = false,
                loggedOut = true,
                message = error ?? "访问令牌无效。"
            });
        }

        var logger = loggerFactory.CreateLogger("BaseCore.JobHost.Session");
        var (alive, message) = await JobHostSessionCheck.CheckAsync(
            httpClientFactory, options.Value, token, logger, cancellationToken);

        if (!alive)
        {
            cookie.Clear(context);
            return Results.Json(new
            {
                ok = false,
                loggedOut = true,
                message = message ?? "登录状态已失效，请重新登录。"
            });
        }

        cookie.Write(context, token, JobHostIdentity.ExpiryUtc(principal));

        var identity = JobHostIdentity.Create(principal, token);
        return Results.Json(new { ok = true, tenantId = identity.TenantId, userName = identity.UserName });
    }

    /// <summary>退出登录：清 Cookie，然后回统一登录入口退出后台会话。</summary>
    private static IResult Logout(HttpContext context, JobHostTokenCookie cookie, JobHostJwtValidator validator, IOptions<JobHostOptions> options)
    {
        // 退出前先看一眼这个令牌是不是平台管理员（2026-11-28 修「平台身份退出后落到租户登录页」）：
        // 后台的 GET /admin/logout 若在会话已经失效时被访问，身份读不出来，只会按默认送去 /admin/login。
        var token = cookie.Read(context);
        var isPlatformUser = false;
        if (!string.IsNullOrWhiteSpace(token))
        {
            var (valid, principal, _) = validator.Validate(token);
            isPlatformUser = valid && JobHostJwtValidator.IsPlatformUser(principal);
        }

        cookie.Clear(context);

        // 登录入口是统一的（BaseCore 后台），退出也只能退在那边：这里只清本服务 Cookie，
        // 后台的 Cookie 与界面会话还在，停在应用登录页会被「应用编码直进」立刻签回来，看起来像没退出。
        // 所以让浏览器去后台的 GET /admin/logout——它会退掉统一会话，再停在统一登录页
        // （带 ?app=jobhost，重新登录后还是回到任务调度）。
        // 地址按「用户从哪个途径进来」算（2026-11-28）：同源时给站内相对路径，配置里的回环地址不发给浏览器，
        // 否则从域名/局域网地址进来的人一退出就落到了 http://127.0.0.1:8888。
        // &plat=1 只在平台身份时追加：后台那边已经没身份可读，靠它才知道该回 /admin/plat-login。
        var redirect = BrowserBaseCoreUrl(context, options.Value)
            + "/admin/logout?app=jobhost"
            + (isPlatformUser ? "&plat=1" : string.Empty);
        return Results.Json(new { ok = true, message = "已退出登录", redirect });
    }

    /// <summary>任务列表（快捷查询 + 分页）。</summary>
    /// <param name="context">请求上下文。</param>
    /// <param name="store">数据访问。</param>
    /// <param name="keyword">关键字：编码 / 名称 / 请求地址模糊匹配。</param>
    /// <param name="pageIndex">页码（默认 1）。</param>
    /// <param name="pageSize">每页条数（默认 15）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static async Task<IResult> ListJobsAsync(
        HttpContext context,
        JobStore store,
        string? keyword,
        int? pageIndex,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var page = await store.QueryAsync(
            identity.TenantId,
            identity.CrossTenant,
            keyword,
            pageIndex ?? 1,
            pageSize ?? 15,
            cancellationToken);

        var jobs = page.Items;

        return Results.Json(new
        {
            ok = true,
            tenantId = identity.TenantId,
            userName = identity.UserName,
            crossTenant = identity.CrossTenant,
            jobs,
            total = page.Total,
            pageIndex = page.PageIndex,
            pageSize = page.PageSize,
            keyword = keyword ?? string.Empty,
            authTypes = BuildAuthTypes(),
            statusTexts = new Dictionary<int, string> { [0] = "未执行", [1] = "成功", [2] = "失败" },
            httpMethods = new[] { "GET", "POST", "PUT", "DELETE" }
        });
    }

    /// <summary>新增/编辑任务。</summary>
    private static async Task<IResult> SaveJobAsync(
        HttpContext context,
        JobSaveRequest request,
        JobStore store,
        JobSchedulerManager manager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        var (ok, error) = await store.SaveAsync(
            request, identity.TenantId, identity.UserId, identity.CrossTenant, cancellationToken);

        if (!ok)
        {
            return Results.Json(new { ok = false, message = error });
        }

        await SyncQuietlyAsync(manager, loggerFactory, cancellationToken);

        return Results.Json(new { ok = true, message = request.Id is > 0 ? "保存成功" : "新增成功" });
    }

    /// <summary>删除任务（软删）。</summary>
    private static async Task<IResult> DeleteJobAsync(
        HttpContext context,
        JobIdRequest request,
        JobStore store,
        JobSchedulerManager manager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        if (!TryParseId(request.Id, out var jobId))
        {
            return Results.Json(new { ok = false, message = "任务 Id 不合法！" });
        }

        var (ok, error) = await store.DeleteAsync(
            jobId, identity.TenantId, identity.CrossTenant, identity.UserId, cancellationToken);

        if (!ok)
        {
            return Results.Json(new { ok = false, message = error });
        }

        await SyncQuietlyAsync(manager, loggerFactory, cancellationToken);

        return Results.Json(new { ok = true, message = "删除成功" });
    }

    /// <summary>启用/停用任务。</summary>
    private static async Task<IResult> ToggleJobAsync(
        HttpContext context,
        JobIdRequest request,
        JobStore store,
        JobSchedulerManager manager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        if (!TryParseId(request.Id, out var jobId))
        {
            return Results.Json(new { ok = false, message = "任务 Id 不合法！" });
        }

        var (ok, error, enabled) = await store.ToggleAsync(
            jobId, identity.TenantId, identity.CrossTenant, identity.UserId, request.Enabled, cancellationToken);

        if (!ok)
        {
            return Results.Json(new { ok = false, message = error });
        }

        await SyncQuietlyAsync(manager, loggerFactory, cancellationToken);

        return Results.Json(new { ok = true, message = enabled ? "已启用" : "已停用", enabled });
    }

    /// <summary>立即执行一次。</summary>
    private static async Task<IResult> RunJobAsync(
        HttpContext context,
        JobIdRequest request,
        JobStore store,
        JobSchedulerManager manager,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        if (!TryParseId(request.Id, out var jobId))
        {
            return Results.Json(new { ok = false, message = "任务 Id 不合法！" });
        }

        var job = await store.FindJobAsync(jobId, cancellationToken);
        if (job is null)
        {
            return Results.Json(new { ok = false, message = "任务不存在或已被删除！" });
        }

        if (!identity.CrossTenant && !string.Equals(job.TenantId, identity.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(new { ok = false, message = "无权操作其它租户的任务！" });
        }

        var (ok, message) = await manager.TriggerAsync(jobId, cancellationToken);
        return Results.Json(new { ok, message });
    }

    /// <summary>任务执行日志。</summary>
    private static async Task<IResult> LogsAsync(
        HttpContext context,
        JobStore store,
        string? jobId,
        CancellationToken cancellationToken)
    {
        var identity = JobHostIdentity.From(context);
        if (identity is null)
        {
            return Unauthorized();
        }

        if (!TryParseId(jobId, out var id))
        {
            return Results.Json(new { ok = false, message = "任务 Id 不合法！" });
        }

        var job = await store.FindJobAsync(id, cancellationToken);
        if (job is null)
        {
            return Results.Json(new { ok = false, message = "任务不存在或已被删除！" });
        }

        if (!identity.CrossTenant && !string.Equals(job.TenantId, identity.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(new { ok = false, message = "无权查看其它租户的任务日志！" });
        }

        var logs = await store.GetLogsAsync(id, identity.TenantId, identity.CrossTenant, cancellationToken);

        return Results.Json(new
        {
            ok = true,
            jobCode = job.Code,
            jobName = job.Name,
            logs = logs.Select(log => new
            {
                id = log.Id.ToString(CultureInfo.InvariantCulture),
                triggerType = string.IsNullOrWhiteSpace(log.TriggerType) ? "Cron" : log.TriggerType,
                startTime = log.StartTime,
                endTime = log.EndTime,
                durationMs = log.DurationMs,
                statusCode = log.StatusCode,
                isSuccess = log.IsSuccess,
                // 排查用：配置里的 Url 是相对路径，最终打到哪台主机看 fullUrl，参数看 requestParams
                url = log.Url,
                fullUrl = log.FullUrl,
                requestParams = log.RequestParams,
                message = log.Message
            })
        });
    }

    private static async Task SyncQuietlyAsync(
        JobSchedulerManager manager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            await manager.SyncAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // 同步失败不影响本次保存：下一轮轮询会补上
            loggerFactory.CreateLogger("BaseCore.JobHost.Endpoints")
                .LogWarning(ex, "保存后立即同步调度失败，将在下一轮轮询重试");
        }
    }

    /// <summary>
    /// 登录后要跳的任务页地址：固定形态是 <c>{PathBase}/jobs</c>（/job/jobs）。
    /// 直接写 "/jobs" 会在子应用部署下跳到站点根。
    /// </summary>
    private static string JobsPath(HttpContext context) => $"{context.Request.PathBase}/jobs";

    private static IResult Unauthorized() =>
        Results.Json(new { ok = false, message = "未登录或登录已过期，请刷新页面重新登录。" }, statusCode: StatusCodes.Status401Unauthorized);

    private static object[] BuildAuthTypes() =>
    [
        new { value = 0, text = "无" },
        new { value = 1, text = "Bearer" },
        new { value = 2, text = "自定义请求头" },
        new { value = 3, text = "Basic" }
    ];

    private static bool TryParseId(string? value, out decimal id) =>
        decimal.TryParse((value ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id);

    private static string ResolveBaseCoreUrl(JobHostOptions options)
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
                message = statusCode >= 200 && statusCode < 300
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
    /// 读 <c>Pages/&lt;file&gt;</c>，并把 <c>{{BASECORE_BASE_URL}}</c> 换成浏览器能用的 BaseCore 地址。
    /// </summary>
    /// <remarks>
    /// 用 <see cref="BrowserBaseCoreUrl"/> 而不是配置原值：配置里的 <c>BaseCoreBaseUrl</c> 是给服务端进程内调用
    /// （登录代理、会话校验）准备的绝对地址，部署侧通常写 <c>http://127.0.0.1:8888</c>；原样发给浏览器的话，
    /// 用户从域名/局域网地址进来时，登录页自动跳转、jobs.html 的 <c>_content</c> 样式与「退出登录」都会跑去本机回环地址。
    /// </remarks>
    private static string LoadPage(IHostEnvironment environment, string fileName, JobHostOptions options, HttpContext context)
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
    /// 与 PrintHost 共用 <see cref="SideHostPaths.BrowserBase"/> 一份判定：配置 origin 与当前请求同源、
    /// 或配置写的是本机回环而请求不是，都返回站内根路径；只有配置真的指向另一个域名时才用绝对地址。
    /// 服务端进程内调用（<see cref="ResolveBaseCoreUrl"/>）仍用配置的绝对地址，两者不要混。
    /// <para>
    /// <c>JobHost:BrowserBaseUrl</c> 是部署侧逃生口：调度服务拆成独立端口/独立域名对外、请求里读不出主应用站点时写死它，
    /// 留空则完全按请求现算（同站子应用、反代前缀都不用配）。
    /// </para>
    /// </remarks>
    private static string BrowserBaseCoreUrl(HttpContext context, JobHostOptions options)
        => SideHostPaths.BrowserBase(
            options.BaseCoreBaseUrl,
            "http://127.0.0.1:5199",
            context.Request.Scheme,
            context.Request.Host.Value,
            context.Request.PathBase.Value,
            options.BrowserBaseUrl);
}
