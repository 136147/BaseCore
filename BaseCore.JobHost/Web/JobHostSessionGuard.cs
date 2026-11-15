using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Web;

/// <summary>
/// 会话存活守卫：把 <see cref="JobHostSessionCheck"/> 的结论缓存一小段时间，
/// 让 <c>/api/**</c> 也认「后台已经退出登录」这件事，而不只是页面首屏那一次探活。
/// </summary>
/// <remarks>
/// 为什么需要它：中间件只验签（<c>jwt.json</c>），退出登录只删 BaseCore 那边的 Redis 缓存，
/// 令牌在被删之前一直签名有效——页面就算先探活、随后 <c>GET /api/jobs</c> 也照样能取到数据，
/// 拿着旧令牌直接打接口同样通。加上守卫后，退出登录最多 <see cref="JobHostOptions.SessionCheckSeconds"/>
/// 秒就对本服务全面生效。
/// <para>
/// 只缓存「存活」结论、不缓存「失效」结论：刚登出再登入不该被旧的否决策略挡住。
/// 缓存键用令牌的 SHA256，避免把明文令牌留在内存字典的键里。
/// </para>
/// </remarks>
public sealed class JobHostSessionGuard(
    IOptions<JobHostOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<JobHostSessionGuard> logger)
{
    /// <summary>缓存条目上限：超过就顺手清理过期项，防止长期运行堆积。</summary>
    private const int MaxEntries = 512;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _alive = new(StringComparer.Ordinal);

    /// <summary>
    /// 确认令牌背后的登录会话仍然有效（命中缓存时不再回问 BaseCore）。
    /// </summary>
    /// <param name="token">访问令牌。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<(bool Alive, string? Message)> EnsureAsync(string? token, CancellationToken cancellationToken)
    {
        var value = JobHostJwtValidator.Normalize(token);
        if (value.Length == 0)
        {
            return (false, "缺少访问令牌：请先登录，或回到后台重新打开本页面。");
        }

        var settings = options.Value;
        var now = DateTimeOffset.UtcNow;
        var key = Fingerprint(value);

        if (_alive.TryGetValue(key, out var until))
        {
            if (until > now)
            {
                return (true, null);
            }

            _alive.TryRemove(key, out _);
        }

        var (alive, message) = await JobHostSessionCheck.CheckAsync(
            httpClientFactory, settings, value, logger, cancellationToken);

        if (!alive)
        {
            _alive.TryRemove(key, out _);
            return (false, message);
        }

        var seconds = Math.Clamp(settings.SessionCheckSeconds, 0, 3600);
        if (seconds > 0)
        {
            _alive[key] = now.AddSeconds(seconds);
            PruneIfNeeded(now);
        }

        return (true, null);
    }

    /// <summary>令牌指纹（SHA256 十六进制），只用做缓存键。</summary>
    private static string Fingerprint(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash);
    }

    private void PruneIfNeeded(DateTimeOffset now)
    {
        if (_alive.Count <= MaxEntries)
        {
            return;
        }

        foreach (var pair in _alive)
        {
            if (pair.Value <= now)
            {
                _alive.TryRemove(pair.Key, out _);
            }
        }
    }
}
