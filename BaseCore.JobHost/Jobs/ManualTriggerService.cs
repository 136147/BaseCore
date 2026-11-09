using BaseCore.JobHost.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Jobs;

/// <summary>
/// 「立即执行」请求的认领服务：每 <see cref="JobHostOptions.ManualPollSeconds"/> 秒扫一次
/// <c>SYS_JOB.RUNNOWTIME</c>，认领到的任务立刻在后台执行一次。
/// </summary>
/// <remarks>
/// <para>
/// 为什么走数据库而不是让 BaseCore 直连调度服务的 HTTP：两者可能分开部署（甚至不同机器、
/// 一个开着一个没开），写库的方式在「独立部署 / 进程内 AutoStart / 多实例」三种形态下都成立，
/// 认领用带条件的 UPDATE（<c>RUNNOWTIME = 读到的值</c>），多个调度实例同时轮询也只会有一次执行。
/// </para>
/// <para>
/// 顺带在启动时把上次进程残留的「执行中」复位成「正常」——上一个进程被强杀时来不及复位。
/// </para>
/// </remarks>
public sealed class ManualTriggerService : BackgroundService
{
    /// <summary>轮询间隔下限（秒）：再小也只是多几次很小的查询。</summary>
    public const int MinPollSeconds = 1;

    private readonly JobStore _store;
    private readonly JobRunner _runner;
    private readonly IOptions<JobHostOptions> _options;
    private readonly ILogger<ManualTriggerService> _logger;

    /// <summary>构造。</summary>
    public ManualTriggerService(
        JobStore store,
        JobRunner runner,
        IOptions<JobHostOptions> options,
        ILogger<ManualTriggerService> logger)
    {
        _store = store;
        _runner = runner;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = Math.Max(MinPollSeconds, _options.Value.ManualPollSeconds);

        // 给数据库驱动一点启动时间，同时把上次进程残留的「执行中」复位
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var reset = await _store.ResetRunningAsync(stoppingToken);
        if (reset > 0)
        {
            _logger.LogInformation("已复位 {Count} 个任务残留的「执行中」状态", reset);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var jobs = await _store.ClaimManualJobsAsync(stoppingToken);
                foreach (var job in jobs)
                {
                    _logger.LogInformation("收到「立即执行」请求：{Code}（{JobId}）", job.Code, job.Id);

                    // 不等待：一个慢任务不能挡住下一轮的认领
                    _ = Task.Run(
                        () => RunOnceAsync(job),
                        CancellationToken.None);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "轮询「立即执行」请求失败，{Interval} 秒后重试", intervalSeconds);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunOnceAsync(SysJob job)
    {
        try
        {
            // 传 job.NextRunTime（而不是 null）：手动执行不该把界面上「下次执行时间」抹掉
            await _runner.RunAsync(job, JobRunner.TriggerManual, job.NextRunTime, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "手动执行任务失败：{Code}", job.Code);
        }
    }
}
