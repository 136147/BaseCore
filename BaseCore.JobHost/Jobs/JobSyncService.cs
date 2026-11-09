using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost.Jobs;

/// <summary>
/// 任务同步后台服务：启动后先同步一次，之后每隔 <see cref="JobHostOptions.PollIntervalSeconds"/> 秒重新同步。
/// </summary>
/// <remarks>
/// 同步失败不退出：数据库短暂不可用、Cron 写错等都只影响本轮，下一轮自动恢复。
/// </remarks>
public sealed class JobSyncService : BackgroundService
{
    private readonly JobSchedulerManager _manager;
    private readonly IOptions<JobHostOptions> _options;
    private readonly ILogger<JobSyncService> _logger;

    /// <summary>构造。</summary>
    public JobSyncService(
        JobSchedulerManager manager,
        IOptions<JobHostOptions> options,
        ILogger<JobSyncService> logger)
    {
        _manager = manager;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = _options.Value.PollIntervalSeconds;
        if (intervalSeconds < 1)
        {
            intervalSeconds = 30;
        }

        // 给 Quartz 宿主服务与数据库驱动一点启动时间
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _manager.SyncAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "任务同步失败，{Interval} 秒后重试。{Hint}", intervalSeconds, BuildHint(ex));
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

    /// <summary>
    /// 库结构落后时给一句能直接照做的中文提示（最常见的是缺 SYS_JOB 的授权三列）。
    /// </summary>
    private static string BuildHint(Exception exception)
    {
        var text = exception.ToString();
        if (text.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("42703", StringComparison.Ordinal))
        {
            return "数据库缺少 SYS_JOB/SYS_JOB_LOG 的列：请先执行 sql/schema/postgresql/0003_job.sql 与 0004_job_auth.sql，" +
                   "或重启一次 BaseCore 让它的 DBInit 自愈补列。";
        }

        if (text.Contains("password authentication failed", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("28P01", StringComparison.Ordinal))
        {
            return "数据库账号或密码不正确：请核对 JobHost:ConnectionString。";
        }

        if (text.Contains("Connection refused", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("failed to connect", StringComparison.OrdinalIgnoreCase))
        {
            return "连不上数据库：请确认 PostgreSQL 已启动、JobHost:ConnectionString 的地址与端口正确。";
        }

        return "请检查 JobHost:ConnectionString 与库表是否就绪。";
    }
}
