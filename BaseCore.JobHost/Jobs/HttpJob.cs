using System.Globalization;
using BaseCore.JobHost.Data;
using Microsoft.Extensions.Logging;
using Quartz;

namespace BaseCore.JobHost.Jobs;

/// <summary>
/// Quartz 任务：按 JobDataMap 里的任务 Id 从数据库读最新配置，调接口，然后把结果直接写库。
/// </summary>
/// <remarks>
/// <para>
/// 数据库是唯一事实来源：触发器只负责「何时执行」，执行时总是重新读一次 SYS_JOB，
/// 这样页面上的改动（地址/授权/超时/重试）最迟在下一轮同步后生效，执行瞬间也不会用到快照旧值。
/// </para>
/// <para>
/// 刻意**不加** <c>[DisallowConcurrentExecution]</c>：上一次还没跑完（接口慢/超时）时，
/// 下一次到点要照常发起，不能排队等待，否则一个慢任务会把后续所有触发都拖成串行。
/// </para>
/// </remarks>
public sealed class HttpJob : IJob
{
    /// <summary>JobDataMap 里任务 Id 的键。</summary>
    public const string JobIdKey = "jobId";

    /// <summary>JobDataMap 里触发方式的键（手动执行时为 Manual）。</summary>
    public const string TriggerTypeKey = "triggerType";

    private readonly JobStore _store;
    private readonly JobRunner _runner;
    private readonly ILogger<HttpJob> _logger;

    /// <summary>构造。</summary>
    public HttpJob(JobStore store, JobRunner runner, ILogger<HttpJob> logger)
    {
        _store = store;
        _runner = runner;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task Execute(IJobExecutionContext context)
    {
        var raw = context.MergedJobDataMap.ContainsKey(JobIdKey)
            ? context.MergedJobDataMap.GetString(JobIdKey)
            : null;
        if (!decimal.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var jobId))
        {
            _logger.LogWarning("任务缺少合法的 JobId（JobDataMap[{Key}]={Value}），已跳过", JobIdKey, raw);
            return;
        }

        var job = await _store.FindJobAsync(jobId, CancellationToken.None);
        if (job is null)
        {
            _logger.LogWarning("任务 {JobId} 已删除，跳过本次执行", jobId);
            return;
        }

        if (!job.IsEnabled)
        {
            _logger.LogInformation("任务 {Code} 已停用，跳过本次执行", job.Code);
            return;
        }

        // 注意：MergedJobDataMap.GetString 在键不存在时会抛 KeyNotFoundException（Quartz 3.x 的行为），
        // 定时触发器只写了 jobId，没写 triggerType，所以这里必须先判存在再用。
        var triggerType = context.MergedJobDataMap.ContainsKey(TriggerTypeKey)
            ? context.MergedJobDataMap.GetString(TriggerTypeKey)
            : null;
        if (string.IsNullOrWhiteSpace(triggerType))
        {
            triggerType = JobRunner.TriggerCron;
        }

        var nextRunTime = context.NextFireTimeUtc?.LocalDateTime;
        await _runner.RunAsync(job, triggerType, nextRunTime, CancellationToken.None);
    }
}
