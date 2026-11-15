using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Web;

/// <summary>
/// 回问 BaseCore：这个令牌背后的登录会话还在不在。
/// </summary>
/// <remarks>
/// 本服务的鉴权只看 <c>jwt.json</c>（验签 + 过期），看不到 BaseCore 的 Redis 登录缓存，
/// 所以「后台退出登录」在本服务眼里毫无痕迹：加密 Cookie 里的令牌依旧签名有效、也没过期，
/// 刷新页面照样拉得到任务列表。用户看到的就是「后台点了退出、回到定时任务页刷新，还是满屏数据」。
/// <para>
/// 修法不是在本服务里复刻那套缓存判断（它连 Redis 都没接），而是问一次 BaseCore 的
/// <c>POST /api/Auth/Session</c>：那条接口自身没有任何业务，答案完全由鉴权链给出——
/// 会话还在就是 200，被退掉/被顶号/令牌与缓存不一致一律 401。
/// </para>
/// <para>
/// 判「失效」只认 401/403；BaseCore 挂了、超时、5xx 都按「还在」处理（fail-open），
/// 不能因为一次网络抖动把用户踢回登录页。
/// </para>
/// </remarks>
public static class JobHostSessionCheck
{
    /// <summary>BaseCore 侧的会话校验接口。</summary>
    public const string SessionPath = "/api/Auth/Session";

    /// <summary>
    /// 校验会话是否仍然有效。
    /// </summary>
    /// <param name="httpClientFactory">HttpClient 工厂。</param>
    /// <param name="options">本服务配置（取 BaseCore 站点地址）。</param>
    /// <param name="token">访问令牌。</param>
    /// <param name="logger">日志。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<(bool Alive, string? Message)> CheckAsync(
        IHttpClientFactory httpClientFactory,
        JobHostOptions options,
        string? token,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var value = JobHostJwtValidator.Normalize(token);
        if (value.Length == 0)
        {
            return (false, "缺少访问令牌：请先登录，或回到后台重新打开本页面。");
        }

        var url = ResolveBaseCoreUrl(options) + SessionPath;

        try
        {
            var client = httpClientFactory.CreateClient(JobHostEndpoints.BaseCoreClientName);

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);

            using var response = await client.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return (true, null);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                // 后台退出登录 / 同一账号在别处登录 / 令牌被刷新过：BaseCore 已经判它无效
                return (false, "登录状态已失效（后台已退出登录），请重新登录。");
            }

            logger.LogWarning(
                "回问 BaseCore 会话状态返回 HTTP {Status}：{Url}，按「仍在登录」处理",
                (int)response.StatusCode,
                url);
            return (true, null);
        }
        catch (Exception ex)
        {
            // BaseCore 不可达（重启中、端口不对、TLS 握手失败）：不能顺手把人踢出去
            logger.LogWarning(ex, "回问 BaseCore 会话状态失败：{Url}，按「仍在登录」处理", url);
            return (true, null);
        }
    }

    /// <summary>取 BaseCore 站点地址（与登录代理、页面注入共用同一口径）。</summary>
    private static string ResolveBaseCoreUrl(JobHostOptions options)
    {
        var url = (options.BaseCoreBaseUrl ?? string.Empty).Trim();
        return url.Length == 0 ? "http://127.0.0.1:5199" : url.TrimEnd('/');
    }
}
