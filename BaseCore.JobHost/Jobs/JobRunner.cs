using BaseCore.JobHost.Data;
using Microsoft.Extensions.Logging;

namespace BaseCore.JobHost.Jobs;

/// <summary>
/// 任务执行器：调一次接口，然后把结果写回 SYS_JOB / SYS_JOB_LOG。
/// 供 Quartz 的 <see cref="HttpJob"/> 与「立即执行一次」共用。
/// </summary>
public sealed class JobRunner
{
    /// <summary>触发方式：定时。</summary>
    public const string TriggerCron = "Cron";

    /// <summary>触发方式：手动。</summary>
    public const string TriggerManual = "Manual";

    private readonly JobStore _store;
    private readonly JobHttpInvoker _invoker;
    private readonly ILogger<JobRunner> _logger;

    /// <summary>构造。</summary>
    public JobRunner(JobStore store, JobHttpInvoker invoker, ILogger<JobRunner> logger)
    {
        _store = store;
        _invoker = invoker;
        _logger = logger;
    }

    /// <summary>执行并落库（不抛异常）。</summary>
    /// <remarks>
    /// <para>
    /// 先抢占「执行中」、执行完（无论成败）复位「正常」：界面靠这个状态区分正常/执行中。
    /// </para>
    /// <para>
    /// 抢占是带条件的 UPDATE（<c>RUNNINGSTATUS = 0</c> 才写 1），所以同一任务<b>不会并发执行</b>：
    /// 定时触发与「立即执行」撞在一起时，后到的那次直接跳过并记日志。用户在后台点「立即执行」时
    /// BaseCore 侧会先报「任务正在执行中」，这里是跨实例、跨触发方式的兜底。
    /// </para>
    /// </remarks>
    public async Task RunAsync(SysJob job, string triggerType, DateTime? nextRunTime, CancellationToken cancellationToken = default)
    {
        var start = DateTime.Now;

        if (!await _store.TryMarkRunningAsync(job.Id, start, CancellationToken.None))
        {
            _logger.LogWarning("任务 {Code} 上一次执行尚未结束，本次触发已跳过（触发方式：{Trigger}）。", job.Code, triggerType);
            return;
        }

        JobInvocationResult result;
        try
        {
            result = await _invoker.InvokeAsync(job, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "任务执行异常：{Code}", job.Code);
            result = new JobInvocationResult
            {
                StatusCode = 0,
                IsSuccess = false,
                Message = "任务执行异常：" + ex.Message
            };
        }
        finally
        {
            await _store.ClearRunningAsync(job.Id, CancellationToken.None);
        }

        var end = DateTime.Now;

        // 落库不跟随取消：任务已被触发，结果必须留下来
        await _store.RecordAsync(job, new JobRunResult
        {
            TriggerType = triggerType,
            StartTime = start,
            EndTime = end,
            StatusCode = result.StatusCode,
            IsSuccess = result.IsSuccess,
            FullUrl = result.FullUrl,
            RequestParams = result.RequestParams,
            Message = result.Message,
            NextRunTime = nextRunTime
        }, CancellationToken.None);

        if (result.IsSuccess)
        {
            _logger.LogInformation("任务执行成功：{Code} {Message}", job.Code, result.Message);
        }
        else
        {
            _logger.LogWarning("任务执行失败：{Code} {Message}", job.Code, result.Message);
        }
    }
}
