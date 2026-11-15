using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace BaseCore.PrintHost.Web;

/// <summary>
/// 调 BaseCore 打印接口的代理。
/// </summary>
/// <remarks>
/// <para>
/// 打印宿主不连库：模板、任务、模板文件都在 BaseCore 的 <c>SYS_PRINT_TEMPLATE</c> / <c>SYS_PRINT_TASK</c> / <c>SYS_FILE</c> 里，
/// 这里只把当前用户的令牌原样带过去（<c>Authorization: Bearer</c>），租户隔离与权限码都由 BaseCore 自己判定。
/// </para>
/// <para>
/// BaseCore 的接口统一包一层 <c>ApiRepData</c>（<c>{ code, succeeded, data, message, timestamp }</c>），
/// 这里负责拆包：成功返回 <c>data</c>，失败把 <c>message</c> 带回去。
/// </para>
/// </remarks>
public sealed class PrintCoreProxy(IHttpClientFactory httpClientFactory, IOptions<PrintHostOptions> options, ILoggerFactory loggerFactory)
{
    /// <summary>代理使用的 HttpClient 名称。</summary>
    public const string ClientName = "basecore";

    private ILogger Logger => loggerFactory.CreateLogger("BaseCore.PrintHost.BaseCoreProxy");

    /// <summary>当前配置里的 BaseCore 地址（去掉末尾斜杠，空则回落 http://127.0.0.1:5199）。</summary>
    public string BaseUrl
    {
        get
        {
            var url = (options.Value.BaseCoreBaseUrl ?? string.Empty).Trim();
            return url.Length == 0 ? "http://127.0.0.1:5199" : url.TrimEnd('/');
        }
    }

    /// <summary>
    /// POST 一个 JSON 到 BaseCore，并把 <c>ApiRepData.data</c> 拆出来。
    /// </summary>
    /// <param name="httpContext">当前请求（用来取用户令牌）。</param>
    /// <param name="path">接口路径，如 <c>/api/SysPrintTemplate/List</c>。</param>
    /// <param name="payload">请求体（null 表示空对象）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <summary>
    /// 打印服务「工作租户」Cookie：平台管理员在打印服务里选定的数据租户。
    /// </summary>
    /// <remarks>
    /// 平台令牌在 BaseCore 侧不带全局租户过滤，打印模板列表会跨租户。这里记住平台管理员
    /// 本次要操作哪个租户（由后台打开设计/预览时带 <c>?tenant=</c> 写入），后续每个接口请求
    /// 都用 <c>X-Print-Tenant</c> 声明给 BaseCore；租户身份不需要这层，直接用令牌里的租户。
    /// </remarks>
    public const string WorkTenantCookieName = "bc_printhost_tenant";

    /// <summary>计算本次请求的数据租户（租户身份=令牌租户；平台身份=地址栏 tenant → Cookie → 令牌租户）。</summary>
    public static string ResolveWorkTenant(HttpContext context)
    {
        var identity = PrintHostIdentity.From(context);
        if (identity is null)
        {
            return string.Empty;
        }

        if (!identity.IsPlatformUser)
        {
            return identity.TenantId;
        }

        var queryTenant = context.Request.Query["tenant"].ToString().Trim();
        if (!string.IsNullOrWhiteSpace(queryTenant))
        {
            return queryTenant;
        }

        if (context.Request.Cookies.TryGetValue(WorkTenantCookieName, out var cookieTenant)
            && !string.IsNullOrWhiteSpace(cookieTenant))
        {
            return cookieTenant.Trim();
        }

        return identity.TenantId;
    }

    public Task<PrintCoreResult> PostAsync(
        HttpContext httpContext, string path, object? payload, CancellationToken cancellationToken)
    {
        var token = PrintHostIdentity.From(httpContext)?.Token ?? (httpContext.Request.Headers.Authorization.ToString() ?? string.Empty);
        return PostWithTokenAsync(httpContext, path, payload, token, cancellationToken);
    }

    /// <summary>
    /// 用**指定令牌**POST 到 BaseCore。
    /// </summary>
    /// <remarks>
    /// 退出登录（<c>POST /api/logout</c>）是匿名路径，中间件不会填充 <see cref="PrintHostIdentity"/>，
    /// 令牌只能从加密 Cookie 里直接读出来 —— 这时候就必须显式传令牌，否则通知不到 BaseCore，
    /// 登录缓存与在线记录会一直留着（用户报的「退出登录也不删除」）。
    /// </remarks>
    public async Task<PrintCoreResult> PostWithTokenAsync(
        HttpContext httpContext, string path, object? payload, string? explicitToken, CancellationToken cancellationToken)
    {
        var token = string.IsNullOrWhiteSpace(explicitToken)
            ? (PrintHostIdentity.From(httpContext)?.Token ?? (httpContext.Request.Headers.Authorization.ToString() ?? string.Empty))
            : explicitToken;
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = token["Bearer ".Length..].Trim();
        }

        var url = BaseUrl + (path.StartsWith('/') ? path : "/" + path);

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload ?? new { }, JsonSerializerOptions), Encoding.UTF8, "application/json");

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        // 消息模块/上报类接口靠这个头认租户；权限码靠令牌里的 claim，这里只是让日志更可读。
        var tenantId = PrintHostIdentity.From(httpContext)?.TenantId;
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            request.Headers.TryAddWithoutValidation("X-Act-Tenant", tenantId);
        }

        // 打印模板按「工作租户」隔离：平台身份必须把用户选定的租户带给 BaseCore（租户身份此头会被忽略）
        var workTenant = ResolveWorkTenant(httpContext);
        if (!string.IsNullOrWhiteSpace(workTenant))
        {
            request.Headers.TryAddWithoutValidation("X-Print-Tenant", workTenant);
        }

        try
        {
            var client = httpClientFactory.CreateClient(ClientName);
            using var response = await client.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            return Parse((int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning(ex, "调用 BaseCore 接口失败：{Url}", url);
            return PrintCoreResult.Failure($"无法连接 BaseCore（{url}）：{ex.Message}", 502);
        }
    }

    /// <summary>
    /// GET 一个接口并把响应体原样取回（条码 SVG 这类非 JSON 内容用）。
    /// </summary>
    /// <remarks>
    /// 为什么不让页面直接 <c>&lt;img src="http://127.0.0.1:5199/api/PrintBarcode/Svg"&gt;</c>：
    /// 那个接口要带登录令牌，<c>img</c> 标签发不出 Authorization 头；跨站还会被 CORS/同源策略挡住。
    /// 由打印宿主用当前会话令牌转一次，页面只认同源的 <c>/api/print/barcode</c>。
    /// </remarks>
    public async Task<(int StatusCode, string? ContentType, byte[] Body)> GetBytesAsync(
        HttpContext httpContext, string pathAndQuery, CancellationToken cancellationToken)
    {
        return await SendBytesAsync(httpContext, HttpMethod.Get, pathAndQuery, null, cancellationToken);
    }

    /// <summary>
    /// POST 一个 JSON 到 BaseCore 并把响应体原样取回（条码 SVG 这类非 JSON 内容用）。
    /// </summary>
    /// <remarks>
    /// BaseCore 侧的接口按仓库约定只有 POST + 请求体（<c>POST /api/PrintBarcode/Svg</c>），
    /// 页面的 <c>&lt;img&gt;</c> 只能发 GET，所以由宿主 GET 进来、改成 POST 打给 BaseCore。
    /// </remarks>
    public async Task<(int StatusCode, string? ContentType, byte[] Body)> PostBytesAsync(
        HttpContext httpContext, string path, object? payload, CancellationToken cancellationToken)
    {
        return await SendBytesAsync(httpContext, HttpMethod.Post, path, payload, cancellationToken);
    }

    private async Task<(int StatusCode, string? ContentType, byte[] Body)> SendBytesAsync(
        HttpContext httpContext, HttpMethod method, string pathOrQuery, object? payload,
        CancellationToken cancellationToken)
    {
        var token = PrintHostIdentity.From(httpContext)?.Token
                    ?? httpContext.Request.Headers.Authorization.ToString();
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = token["Bearer ".Length..].Trim();
        }

        var url = BaseUrl + (pathOrQuery.StartsWith('/') ? pathOrQuery : "/" + pathOrQuery);

        using var request = new HttpRequestMessage(method, url);
        if (method == HttpMethod.Post)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(payload ?? new { }, JsonSerializerOptions), Encoding.UTF8, "application/json");
        }

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var tenantId = PrintHostIdentity.From(httpContext)?.TenantId;
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            request.Headers.TryAddWithoutValidation("X-Act-Tenant", tenantId);
        }

        // 打印模板按「工作租户」隔离：平台身份必须把用户选定的租户带给 BaseCore（租户身份此头会被忽略）
        var workTenant = ResolveWorkTenant(httpContext);
        if (!string.IsNullOrWhiteSpace(workTenant))
        {
            request.Headers.TryAddWithoutValidation("X-Print-Tenant", workTenant);
        }

        try
        {
            var client = httpClientFactory.CreateClient(ClientName);
            using var response = await client.SendAsync(request, cancellationToken);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return ((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(), bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning(ex, "调用 BaseCore 接口失败：{Url}", url);
            return (502, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes($"无法连接 BaseCore：{ex.Message}"));
        }
    }

    private static PrintCoreResult Parse(int statusCode, string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return statusCode is >= 200 and < 300
                ? PrintCoreResult.Success(default)
                : PrintCoreResult.Failure($"BaseCore 返回空响应（HTTP {statusCode}）。", statusCode);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return statusCode is >= 200 and < 300
                    ? PrintCoreResult.Success(root.Clone())
                    : PrintCoreResult.Failure($"BaseCore 返回格式无法识别（HTTP {statusCode}）。", statusCode);
            }

            var hasEnvelope = TryGet(root, "succeeded", out _);
            if (!hasEnvelope)
            {
                // 不是统一结果（例如 /api/auth/login 之类直接返回业务对象），原样透传
                return statusCode is >= 200 and < 300
                    ? PrintCoreResult.Success(root.Clone())
                    : PrintCoreResult.Failure($"BaseCore 调用失败（HTTP {statusCode}）。", statusCode);
            }

            var succeeded = TryGet(root, "succeeded", out var flag)
                            && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
                            && flag.GetBoolean();

            var message = ReadMessage(root);

            if (!succeeded || statusCode is < 200 or >= 300)
            {
                return PrintCoreResult.Failure(
                    string.IsNullOrWhiteSpace(message) ? $"BaseCore 调用失败（HTTP {statusCode}）。" : message,
                    statusCode);
            }

            return TryGet(root, "data", out var data) ? PrintCoreResult.Success(data.Clone()) : PrintCoreResult.Success(default);
        }
        catch (JsonException)
        {
            return PrintCoreResult.Failure($"BaseCore 返回的不是 JSON（HTTP {statusCode}）。", statusCode);
        }
    }

    /// <summary>
    /// 取失败消息。BaseCore 的 <c>message</c> 在严格校验失败时是对象/数组
    /// （如 <c>{"$.id":["The JSON value could not be converted to System.Decimal."]}</c>），
    /// 直接丢掉会让界面只剩一句「BaseCore 调用失败（HTTP 400）」——这里展开成可读文本。
    /// </summary>
    private static string? ReadMessage(JsonElement root)
    {
        if (!TryGet(root, "message", out var message))
        {
            return null;
        }

        switch (message.ValueKind)
        {
            case JsonValueKind.String:
                return message.GetString();
            case JsonValueKind.Array:
                {
                    var items = message.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .ToList();
                    return items.Count > 0 ? string.Join("；", items) : message.GetRawText();
                }
            case JsonValueKind.Object:
                {
                    var parts = new List<string>();
                    foreach (var field in message.EnumerateObject())
                    {
                        switch (field.Value.ValueKind)
                        {
                            case JsonValueKind.String:
                                parts.Add($"{field.Name}：{field.Value.GetString()}");
                                break;
                            case JsonValueKind.Array:
                                foreach (var item in field.Value.EnumerateArray())
                                {
                                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                                    {
                                        parts.Add($"{field.Name}：{item.GetString()}");
                                    }
                                }

                                break;
                        }
                    }

                    return parts.Count > 0 ? string.Join("；", parts) : message.GetRawText();
                }
            case JsonValueKind.Undefined:
            case JsonValueKind.Null:
                return null;
            default:
                return message.GetRawText();
        }
    }

    private static bool TryGet(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}

/// <summary>代理调用的结果。</summary>
/// <param name="Ok">是否成功（BaseCore 的 <c>succeeded</c>）。</param>
/// <param name="Data">拆包后的 <c>data</c>（可能为 default）。</param>
/// <param name="Message">失败消息。</param>
/// <param name="StatusCode">上游 HTTP 状态码。</param>
public sealed record PrintCoreResult(bool Ok, JsonElement Data, string? Message, int StatusCode)
{
    /// <summary>成功。</summary>
    public static PrintCoreResult Success(JsonElement data) => new(true, data, null, 200);

    /// <summary>失败。</summary>
    public static PrintCoreResult Failure(string? message, int statusCode) => new(false, default, message, statusCode);
}
