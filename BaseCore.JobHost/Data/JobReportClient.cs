using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Data;

/// <summary>
/// 把一次任务执行结果回传给 BaseCore（<c>POST /api/UiJobReport/Report</c>），由 BaseCore 负责
/// 更新 <c>SYS_JOB</c> 汇总列，并把明细行进 <c>basecore.job.log</c> 队列异步写 <c>SYS_JOB_LOG</c>。
/// </summary>
/// <remarks>
/// <para>
/// 为什么不让调度侧直写 <c>SYS_JOB_LOG</c>：任务日志是高频、可丢可补的数据，走队列才能扛住
/// 「几十个任务每分钟一次」的写入；由 BaseCore 单点决定落库方式，队列开/关都不用改调度侧。
/// </para>
/// <para>
/// 未配置 <see cref="JobHostOptions.Token"/>（没有 <c>job:*</c> 接口令牌）时 <see cref="IsConfigured"/> 为 false，
/// <see cref="JobStore.RecordAsync"/> 会退回直写数据库——单机试跑不配令牌也能看到日志。
/// </para>
/// </remarks>
public sealed class JobReportClient(
    IHttpClientFactory factory,
    IOptionsMonitor<JobHostOptions> options,
    ILogger<JobReportClient> logger)
{
    /// <summary>HttpClient 名称。</summary>
    public const string ClientName = "basecore-jobhost-report";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>是否具备回传条件（配了 BaseCore 地址与调度令牌）。</summary>
    public bool IsConfigured
    {
        get
        {
            var value = options.CurrentValue;
            return !string.IsNullOrWhiteSpace(value.BaseCoreBaseUrl) && !string.IsNullOrWhiteSpace(value.Token);
        }
    }

    /// <summary>
    /// 回传一次执行结果；任何失败都只记日志并返回 false（由调用方决定是否直写兜底）。
    /// </summary>
    public async Task<bool> ReportAsync(SysJob job, JobRunResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(result);

        if (!IsConfigured)
        {
            return false;
        }

        var current = options.CurrentValue;
        var url = current.BaseCoreBaseUrl.TrimEnd('/') + "/api/UiJobReport/Report";

        var payload = new
        {
            jobId = job.Id,
            jobCode = job.Code,
            jobName = job.Name,
            core = job.Core,
            url = job.Url,
            // 完整地址与参数由调度侧回填：BaseCore 拿不到「服务地址 / JobHost:ApiBaseUrl」拼出来的最终结果
            fullUrl = result.FullUrl,
            requestParams = result.RequestParams,
            httpMethod = job.HttpMethod,
            triggerType = result.TriggerType,
            startTime = result.StartTime,
            endTime = result.EndTime,
            durationMs = result.DurationMs,
            statusCode = result.StatusCode,
            isSuccess = result.IsSuccess,
            message = result.Message,
            nextRunTime = result.NextRunTime,
            // 平台身份必须由服务端按令牌判定，这里只把任务的租户带上做兜底（BaseCore 以任务自身 TenantId 为准）
            tenantId = job.TenantId
        };

        try
        {
            var client = factory.CreateClient(ClientName);

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };

            // 调度令牌：Scopes 含 job:*，JwtHandler 会跳过路径与平台隔离校验（IP 白名单/有效期照旧）。
            request.Headers.TryAddWithoutValidation("X-Api-Token", current.Token);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + current.Token);

            if (!string.IsNullOrWhiteSpace(job.TenantId))
            {
                request.Headers.TryAddWithoutValidation("X-Act-Tenant", job.TenantId);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "[JobReport] 回传任务结果失败：{Status}（jobId={JobId}，{Code}）",
                    (int)response.StatusCode,
                    job.Id,
                    job.Code);
                return false;
            }

            // BaseCore 的统一结果包装：{ code, succeeded, message, data }
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(body)
                && body.TrimStart().StartsWith('{')
                && JsonDocument.Parse(body).RootElement.TryGetProperty("succeeded", out var succeeded)
                && succeeded.ValueKind == JsonValueKind.False)
            {
                logger.LogWarning("[JobReport] 回传被拒绝（jobId={JobId}，{Code}）：{Body}", job.Id, job.Code, body);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[JobReport] 回传任务结果异常（jobId={JobId}，{Code}）", job.Id, job.Code);
            return false;
        }
    }
}
