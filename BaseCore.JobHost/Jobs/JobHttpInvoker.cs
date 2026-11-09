using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BaseCore.JobHost.Data;

namespace BaseCore.JobHost.Jobs;

/// <summary>一次 HTTP 调用的结果。</summary>
public sealed class JobInvocationResult
{
    /// <summary>HTTP 状态码（0 表示未拿到响应）。</summary>
    public int StatusCode { get; set; }

    /// <summary>是否成功（2xx）。</summary>
    public bool IsSuccess { get; set; }

    /// <summary>实际调用的完整地址（含 http(s)://主机:端口 与查询串）。</summary>
    public string FullUrl { get; set; } = string.Empty;

    /// <summary>实际发出去的参数：GET 是查询串，其余方法是请求体原文。</summary>
    public string RequestParams { get; set; } = string.Empty;

    /// <summary>结果说明。</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// 按 SYS_JOB 的配置发起 HTTP 调用：拼地址、拼授权头、合并附加头、超时与重试。
/// </summary>
public sealed class JobHttpInvoker
{
    /// <summary>专用 HttpClient 名称（超时由任务自己的超时设置控制，客户端本身不设超时）。</summary>
    public const string ClientName = "basecore-jobhost-invoker";

    private static readonly string[] BodyMethods = ["POST", "PUT", "DELETE", "PATCH"];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<JobHostOptions> _options;
    private readonly ILogger<JobHttpInvoker> _logger;

    /// <summary>构造。</summary>
    public JobHttpInvoker(
        IHttpClientFactory httpClientFactory,
        IOptions<JobHostOptions> options,
        ILogger<JobHttpInvoker> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    /// <summary>执行任务（含重试）。不会抛异常，失败信息放在返回值里。</summary>
    public async Task<JobInvocationResult> InvokeAsync(SysJob job, CancellationToken cancellationToken = default)
    {
        var timeoutSeconds = job.TimeoutSeconds;
        if (timeoutSeconds <= 0)
        {
            timeoutSeconds = Math.Max(1, _options.Value.DefaultTimeoutSeconds);
        }

        var retryCount = job.RetryCount;
        if (retryCount < 0)
        {
            retryCount = Math.Max(0, _options.Value.DefaultRetryCount);
        }
        else if (retryCount > JobStore.MaxRetryCount)
        {
            retryCount = JobStore.MaxRetryCount;
        }

        JobInvocationResult result = new() { Message = "任务未执行" };

        for (var attempt = 0; attempt <= retryCount; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var stopwatch = Stopwatch.StartNew();
            // 完整地址与参数在 try 外面声明：超时/异常分支也要记下来，否则失败的行只剩「调用异常」，没法复现
            var fullUrl = string.Empty;
            var requestParams = string.Empty;
            try
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

                using var request = BuildRequest(job, out fullUrl, out requestParams);
                var client = _httpClientFactory.CreateClient(ClientName);

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutSource.Token);
                var body = await SafeReadAsync(response, timeoutSource.Token);

                stopwatch.Stop();
                result = new JobInvocationResult
                {
                    StatusCode = (int)response.StatusCode,
                    IsSuccess = response.IsSuccessStatusCode,
                    FullUrl = fullUrl,
                    RequestParams = requestParams,
                    Message = response.IsSuccessStatusCode
                        ? $"HTTP {(int)response.StatusCode}，耗时 {stopwatch.ElapsedMilliseconds} ms"
                        : $"HTTP {(int)response.StatusCode}，耗时 {stopwatch.ElapsedMilliseconds} ms，响应：{Truncate(body, 300)}"
                };

                if (response.IsSuccessStatusCode)
                {
                    return result;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                result = new JobInvocationResult
                {
                    StatusCode = 0,
                    IsSuccess = false,
                    FullUrl = fullUrl,
                    RequestParams = requestParams,
                    Message = $"请求超时（超过 {timeoutSeconds} 秒未返回），已耗时 {stopwatch.ElapsedMilliseconds} ms"
                };
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogWarning(ex, "任务调用失败：{Code} {Url}", job.Code, job.Url);
                result = new JobInvocationResult
                {
                    StatusCode = 0,
                    IsSuccess = false,
                    FullUrl = fullUrl,
                    RequestParams = requestParams,
                    Message = $"调用异常（耗时 {stopwatch.ElapsedMilliseconds} ms）：{ex.Message}"
                };
            }

            if (attempt < retryCount)
            {
                // 线性退避，避免失败瞬间连续打满目标接口
                await Task.Delay(TimeSpan.FromMilliseconds(200 * (attempt + 1)), cancellationToken);
            }
        }

        return result;
    }

    /// <summary>按任务配置构造请求（地址、方法、参数、授权头、附加头）。</summary>
    public HttpRequestMessage BuildRequest(SysJob job) => BuildRequest(job, out _, out _);

    /// <summary>
    /// 按任务配置构造请求，并带出「实际调用的完整地址」与「实际发出去的参数」。
    /// </summary>
    /// <param name="job">任务配置。</param>
    /// <param name="fullUrl">最终请求地址（含 http(s)://主机:端口 与查询串）。</param>
    /// <param name="requestParams">实际参数：GET 是拼进地址的查询串（不带前导 ?），其余方法是请求体原文。</param>
    public HttpRequestMessage BuildRequest(SysJob job, out string fullUrl, out string requestParams)
    {
        var url = ResolveUrl(job.Url, job.BaseUrl);
        var method = (job.HttpMethod ?? "POST").Trim().ToUpperInvariant();
        method = method.Length == 0 ? "POST" : method;

        var parameters = (job.Params ?? string.Empty).Trim();
        var requestUrl = url;
        var sentParams = string.Empty;

        if (!string.IsNullOrEmpty(parameters) && method == "GET")
        {
            // GET 的查询串：支持 a=1&b=2 直写，也支持 JSON 对象
            var query = parameters.StartsWith('{') ? ToQueryString(parameters) : parameters;
            if (!string.IsNullOrEmpty(query))
            {
                sentParams = query.TrimStart('?');
                requestUrl = url + (url.Contains('?') ? "&" : "?") + sentParams;
            }
        }
        else if (!string.IsNullOrEmpty(parameters) && BodyMethods.Contains(method))
        {
            sentParams = parameters;
        }

        var request = new HttpRequestMessage(new HttpMethod(method), requestUrl);

        if (BodyMethods.Contains(method) && !string.IsNullOrEmpty(parameters))
        {
            var mediaType = LooksLikeJson(parameters) ? "application/json" : "text/plain";
            request.Content = new StringContent(parameters, Encoding.UTF8, mediaType);
        }

        ApplyAuthorization(request, job);
        ApplyHeaders(request, job.Headers);

        fullUrl = requestUrl;
        requestParams = sentParams;

        return request;
    }

    /// <summary>
    /// 相对地址补全：优先用任务自己的「服务地址」（调外部系统时可写 IP:端口），
    /// 没填才回落到 <c>JobHost:ApiBaseUrl</c>（调本平台接口的默认值）。
    /// </summary>
    public string ResolveUrl(string? url, string? jobBaseUrl = null)
    {
        var value = (url ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return value;
        }

        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var baseUrl = (jobBaseUrl ?? string.Empty).Trim();
        if (baseUrl.Length == 0)
        {
            baseUrl = (_options.Value.ApiBaseUrl ?? string.Empty).Trim();
        }

        if (baseUrl.Length == 0)
        {
            baseUrl = "http://127.0.0.1:5199";
        }

        return baseUrl.TrimEnd('/') + (value.StartsWith('/') ? value : "/" + value);
    }

    private static void ApplyAuthorization(HttpRequestMessage request, SysJob job)
    {
        var token = (job.AuthToken ?? string.Empty).Trim();
        if (token.Length == 0)
        {
            return;
        }

        switch (job.AuthType)
        {
            case 1:
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                break;
            case 2:
                var headerName = (job.AuthHeaderName ?? string.Empty).Trim();
                if (headerName.Length == 0)
                {
                    headerName = JobStore.DefaultAuthHeaderName;
                }

                request.Headers.TryAddWithoutValidation(headerName, token);
                break;
            case 3:
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(token));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
                break;
            default:
                break;
        }
    }

    private static void ApplyHeaders(HttpRequestMessage request, string? headersJson)
    {
        var text = (headersJson ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(property.Name))
                {
                    continue;
                }

                var value = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Null => string.Empty,
                    _ => property.Value.GetRawText()
                };

                // 同名头以 Headers 为准：先移除授权阶段加上的同名头
                if (request.Headers.Contains(property.Name))
                {
                    request.Headers.Remove(property.Name);
                }

                if (request.Content is not null && request.Content.Headers.Contains(property.Name))
                {
                    request.Content.Headers.Remove(property.Name);
                }

                if (!request.Headers.TryAddWithoutValidation(property.Name, value))
                {
                    request.Content?.Headers.TryAddWithoutValidation(property.Name, value);
                }
            }
        }
    }

    private static bool LooksLikeJson(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    private static string ToQueryString(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var value = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()
                    : property.Value.GetRawText();

                if (builder.Length > 0)
                {
                    builder.Append('&');
                }

                builder.Append(Uri.EscapeDataString(property.Name))
                    .Append('=')
                    .Append(Uri.EscapeDataString(value ?? string.Empty));
            }

            return builder.ToString();
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static async Task<string> SafeReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength] + "…";
    }
}
