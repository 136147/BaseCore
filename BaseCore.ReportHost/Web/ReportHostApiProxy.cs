using System.Net.Http.Headers;
using System.Text.Json;

namespace BaseCore.ReportHost.Web;

/// <summary>
/// <c>/api/**</c> 反向代理：把请求原样转发到 BaseCore，并把响应原样写回。
/// </summary>
/// <remarks>
/// 报表服务刻意<b>不</b>自己做鉴权：
/// <list type="bullet">
/// <item>令牌校验、权限码、租户隔离、数据权限都在 BaseCore 的 <c>JwtHandler</c> 与报表服务里，
/// 复制一份到这边只会产生两套口径；</item>
/// <item>这边只需要把浏览器的 <c>Authorization: Bearer &lt;token&gt;</c> 透传过去，
/// 所以也不需要 JWT 公钥/私钥文件（发布目录里没有密钥）。</item>
/// </list>
/// 白名单（<see cref="ReportHostOptions.AllowedApiPrefixes"/>）保证这个服务只转发报表相关接口，
/// 不会变成访问 BaseCore 任意接口的匿名跳板。
/// </remarks>
public static class ReportHostApiProxy
{
    /// <summary><see cref="IHttpClientFactory"/> 里的客户端名。</summary>
    public const string ClientName = "basecore";

    /// <summary>允许转发的方法。</summary>
    public static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    /// <summary>这些请求头由 HttpClient 自己算，不能手工复制。</summary>
    private static readonly HashSet<string> SkipHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Connection", "Transfer-Encoding", "Keep-Alive", "Upgrade", "Proxy-Connection"
    };

    /// <summary>处理一次转发。</summary>
    public static async Task HandleAsync(
        HttpContext context,
        IHttpClientFactory factory,
        ReportHostOptions options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(ReportHostApiProxy));
        var path = context.Request.Path.Value ?? string.Empty;

        if (!options.IsAllowedPath(path))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(
                new { succeeded = false, message = $"报表服务只转发报表相关接口，已拒绝：{path}" },
                cancellationToken);
            return;
        }

        var target = $"{options.BaseCoreBaseUrl.TrimEnd('/')}{path}{context.Request.QueryString}";
        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), target);

        var hasBody = context.Request.ContentLength is > 0
                      || context.Request.Headers.ContainsKey("Transfer-Encoding");
        if (hasBody || HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method))
        {
            request.Content = new StreamContent(context.Request.Body);
        }

        foreach (var header in context.Request.Headers)
        {
            if (SkipHeaders.Contains(header.Key))
            {
                continue;
            }

            var values = header.Value.ToArray();
            if (!request.Headers.TryAddWithoutValidation(header.Key, values))
            {
                request.Content?.Headers.TryAddWithoutValidation(header.Key, values);
            }
        }

        // 代理自身标识：BaseCore 的日志里能看出这次调用是报表服务转过去的。
        request.Headers.TryAddWithoutValidation("X-Report-Host", "1");

        var client = factory.CreateClient(ClientName);
        try
        {
            using var response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            context.Response.StatusCode = (int)response.StatusCode;
            CopyResponseHeader(response, context, "Content-Type");
            CopyResponseHeader(response, context, "Content-Disposition");
            CopyResponseHeader(response, context, "Content-Encoding");

            // 响应体可能与压缩有关，交给 BaseCore 的响应头原样带出（Content-Encoding 已复制，长度由流决定）
            await response.Content.CopyToAsync(context.Response.Body, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 浏览器关了页面，不用记错误
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "[ReportHost] 转发 {Method} {Path} 失败（{Target}）", context.Request.Method, path, target);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                await context.Response.WriteAsJsonAsync(
                    new { succeeded = false, message = "报表服务连不上 BaseCore：请确认站点已启动、ReportHost:BaseCoreBaseUrl 配置正确。" },
                    cancellationToken);
            }
        }
    }

    private static void CopyResponseHeader(HttpResponseMessage response, HttpContext context, string name)
    {
        if (!response.Content.Headers.TryGetValues(name, out var values)
            && !response.Headers.TryGetValues(name, out values))
        {
            return;
        }

        context.Response.Headers[name] = string.Join(", ", values);
    }
}
