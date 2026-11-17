using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表订阅的 HTTP 回调推送：快照生成后把摘要 JSON POST 到订阅里配置的地址。
/// </summary>
/// <remarks>
/// 为什么用 HTTP 回调而不是直接发邮件：消息中心在演示环境是关闭的，邮件通道也要求每条
/// 消息都有收件人账号；回调地址不依赖消息模块，对方系统（告警平台 / 自动化流水线 /
/// 企业微信机器人 Webhook）都能直接接。
/// 安全口径与 HTTP 数据集一致：只允许 http/https、默认只允许公网地址（DNS 解析后的每个 IP
/// 都要是公网），内网调试需显式打开 <c>Report:AllowPrivateNetwork</c>。
/// 推送失败只写执行日志、不重试——重试交给下一次 Cron，避免堆积重复告警。
/// </remarks>
internal static class ReportSubscriptionPush
{
    /// <summary>最多推送的地址数（一行一个，避免一次执行打几百个回调）。</summary>
    private const int MaxTargets = 20;

    private const int TimeoutSeconds = 15;
    private const int MaxErrorChars = 300;
    private const int MaxErrorBodyChars = 200;

    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// 解析推送地址：按换行/逗号/分号/空白拆分，去重、只留 http(s)、最多 <see cref="MaxTargets"/> 个。
    /// </summary>
    public static IReadOnlyList<string> Parse(string? recipients)
    {
        if (string.IsNullOrWhiteSpace(recipients))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var raw in recipients.Split(
                     [',', ';', '，', '；', ' ', '\r', '\n', '\t'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            if (seen.Add(raw))
            {
                list.Add(raw);
            }

            if (list.Count >= MaxTargets)
            {
                break;
            }
        }

        return list;
    }

    /// <summary>
    /// 推送一次执行摘要。返回成功/失败地址数与第一条错误说明（失败不抛异常）。
    /// </summary>
    public static async Task<(int Ok, int Failed, string? Error)> SendAsync(
        SysReportSubscription subscription,
        SysReport report,
        ReportSubscriptionRunResult result,
        string? fileKey,
        string? fileName,
        CancellationToken cancellationToken = default)
    {
        var targets = Parse(subscription.Recipients);
        if (targets.Count == 0)
        {
            return (0, 0, null);
        }

        var body = JsonSerializer.Serialize(new
        {
            @event = "report.subscription",
            code = subscription.Code,
            name = subscription.Subject ?? subscription.Name,
            reportCode = report.Code,
            reportName = report.Name,
            runTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            rowCount = result.RowCount,
            durationMs = result.DurationMs,
            fileKey,
            fileName,
            message = result.Message
        });

        var ok = 0;
        var failed = 0;
        string? error = null;

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)
                    || !await ReportHttpExecutor.IsAllowedAsync(uri, cancellationToken))
                {
                    failed++;
                    error ??= $"地址不在允许范围（内网或非 http/https）：{Trim(target)}";
                    continue;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
                using var content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await Http.PostAsync(uri, content, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    ok++;
                }
                else
                {
                    failed++;
                    var snippet = await ReadSnippetAsync(response, timeout.Token);
                    error ??= $"HTTP {(int)response.StatusCode}：{snippet}";
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                failed++;
                error ??= exception.Message;
            }
        }

        return (ok, failed, error is null ? null : Trim(error, MaxErrorChars));
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };

        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static async Task<string> ReadSnippetAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[MaxErrorBodyChars];
            var read = await reader.ReadBlockAsync(buffer, cancellationToken);
            return Trim(new string(buffer, 0, read).Replace('\r', ' ').Replace('\n', ' '), MaxErrorBodyChars);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Trim(string value, int max = MaxErrorChars)
        => value.Length <= max ? value : value[..max] + "…";
}
