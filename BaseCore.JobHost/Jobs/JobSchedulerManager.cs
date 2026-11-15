using System.Collections.Concurrent;
using System.Globalization;
using BaseCore.JobHost.Data;
using Microsoft.Extensions.Logging;
using Quartz;
using Quartz.Impl.Matchers;

namespace BaseCore.JobHost.Jobs;

/// <summary>一轮同步的结果统计。</summary>
public sealed record JobSyncCounts(int Created, int Removed, int Unchanged, int Invalid);

/// <summary>
/// 调度器管理：每轮从 SYS_JOB 读取配置，按「任务签名」比对后重建/移除触发器，
/// 并提供「立即执行一次」。
/// </summary>
/// <remarks>
/// JobKey 只按任务 Id 生成（<c>job-{Id}</c>，组 <c>jobs</c>）——Id 是雪花主键，全局唯一，
/// 所以不需要把租户编进 Key。任务签名覆盖所有会影响执行行为的列（cron/url/method/params/headers/auth*/timeout/retry），
/// 只有签名变化才重建触发器，避免每轮轮询都抖动调度。
/// </remarks>
public sealed class JobSchedulerManager
{
    /// <summary>所有任务触发器所在的组。</summary>
    public const string JobGroup = "jobs";

    private readonly ISchedulerFactory _schedulerFactory;
    private readonly JobStore _store;
    private readonly JobRunner _runner;
    private readonly ILogger<JobSchedulerManager> _logger;

    private readonly ConcurrentDictionary<decimal, string> _signatures = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>构造。</summary>
    public JobSchedulerManager(
        ISchedulerFactory schedulerFactory,
        JobStore store,
        JobRunner runner,
        ILogger<JobSchedulerManager> logger)
    {
        _schedulerFactory = schedulerFactory;
        _store = store;
        _runner = runner;
        _logger = logger;
    }

    /// <summary>按任务 Id 生成 JobKey。</summary>
    public static JobKey BuildJobKey(decimal jobId) => new(BuildJobName(jobId), JobGroup);

    /// <summary>任务名：<c>job-{Id}</c>。</summary>
    public static string BuildJobName(decimal jobId) => "job-" + jobId.ToString(CultureInfo.InvariantCulture);

    /// <summary>触发器名：<c>job-{Id}-trigger</c>。</summary>
    public static string BuildTriggerName(decimal jobId) => BuildJobName(jobId) + "-trigger";

    /// <summary>
    /// 同步一次：新增/更新/移除触发器，并把下次执行时间回写到 SYS_JOB。
    /// </summary>
    public async Task<JobSyncCounts> SyncAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
            var jobs = await _store.GetSchedulableJobsAsync(cancellationToken);

            var active = new Dictionary<decimal, SysJob>();
            var invalid = 0;
            foreach (var job in jobs)
            {
                var cron = (job.Cron ?? string.Empty).Trim();
                if (cron.Length == 0 || !CronExpression.IsValidExpression(cron))
                {
                    invalid++;
                    _signatures.TryRemove(job.Id, out _);
                    _logger.LogWarning(
                        "任务 {Code}({JobId}) 的 Cron 表达式不合法，已跳过调度：{Cron}",
                        job.Code, job.Id, job.Cron);
                    continue;
                }

                active[job.Id] = job;
            }

            var created = 0;
            var removed = 0;
            var unchanged = 0;

            // 1. 移除不该再存在的任务（停用、删除、Cron 变为非法）
            var existingKeys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(JobGroup), cancellationToken);
            foreach (var key in existingKeys)
            {
                var jobId = ParseJobId(key);
                if (jobId is not null && active.ContainsKey(jobId.Value))
                {
                    continue;
                }

                await scheduler.DeleteJob(key, cancellationToken);
                removed++;
                if (jobId is not null)
                {
                    _signatures.TryRemove(jobId.Value, out _);
                }
            }

            // 2. 新增或按签名重建
            foreach (var (jobId, job) in active)
            {
                var key = BuildJobKey(jobId);
                var signature = BuildSignature(job);
                var exists = await scheduler.CheckExists(key, cancellationToken);

                if (exists && _signatures.TryGetValue(jobId, out var previous) && previous == signature)
                {
                    unchanged++;
                    continue;
                }

                if (exists)
                {
                    await scheduler.DeleteJob(key, cancellationToken);
                }

                var detail = JobBuilder.Create<HttpJob>()
                    .WithIdentity(key)
                    .WithDescription($"{job.Code} {job.Name}".Trim())
                    .UsingJobData(HttpJob.JobIdKey, jobId.ToString(CultureInfo.InvariantCulture))
                    .Build();

                var trigger = TriggerBuilder.Create()
                    .WithIdentity(BuildTriggerName(jobId), JobGroup)
                    .WithCronSchedule(job.Cron!.Trim(), builder => builder
                        .InTimeZone(TimeZoneInfo.Local)
                        // 错过的触发补跑一次（DoNothing 会让「服务重启/卡顿期间」的触发直接丢掉）
                        .WithMisfireHandlingInstructionFireAndProceed())
                    .Build();

                await scheduler.ScheduleJob(detail, trigger, cancellationToken);
                _signatures[jobId] = signature;
                created++;

                var next = await GetNextFireTimeAsync(scheduler, key, cancellationToken);
                if (next is not null && next != job.NextRunTime)
                {
                    await _store.UpdateNextRunTimeAsync(jobId, next, cancellationToken);
                }
            }

            if (created > 0 || removed > 0)
            {
                _logger.LogInformation(
                    "任务同步完成：新增/更新 {Created}，移除 {Removed}，未变化 {Unchanged}，Cron 非法 {Invalid}",
                    created, removed, unchanged, invalid);
            }

            return new JobSyncCounts(created, removed, unchanged, invalid);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 立即执行一次（调度服务自带的页面「立即执行」用）。
    /// 已在调度中的走 Quartz，未启用/未调度的在后台直接执行一次；
    /// 两种情况都由 <see cref="JobRunner"/> 负责「执行中 / 正常」状态与结果落库。
    /// </summary>
    public async Task<(bool Ok, string Message)> TriggerAsync(decimal jobId, CancellationToken cancellationToken = default)
    {
        var job = await _store.FindJobAsync(jobId, cancellationToken);
        if (job is null)
        {
            return (false, "任务不存在或已被删除！");
        }

        // 并发闸门（第一层）：正在执行中的任务直接拒绝，把原因原样带给界面
        if (job.RuntimeStatus == 1)
        {
            return (false, "任务正在执行中，请等本次执行结束后再触发！");
        }

        // 已经有一条「立即执行」在排队（RUNNOWTIME 非空）时不再叠加，否则同一秒会被认领两次
        if (job.RunNowTime is not null)
        {
            return (false, "该任务已有一条「立即执行」请求在排队，请稍后再试。");
        }

        var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
        var key = BuildJobKey(jobId);

        if (await scheduler.CheckExists(key, cancellationToken))
        {
            var data = new JobDataMap();
            data.Put(HttpJob.TriggerTypeKey, JobRunner.TriggerManual);
            await scheduler.TriggerJob(key, data, cancellationToken);
            return (true, "已提交执行，稍后刷新列表即可看到结果。");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _runner.RunAsync(job, JobRunner.TriggerManual, null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "手动执行任务失败：{Code}", job.Code);
            }
        }, CancellationToken.None);

        return (true, "任务当前未启用（不在调度中），已在后台直接执行一次，稍后刷新列表即可看到结果。");
    }

    private static decimal? ParseJobId(JobKey key)
    {
        var name = key.Name ?? string.Empty;
        if (!name.StartsWith("job-", StringComparison.Ordinal))
        {
            return null;
        }

        return decimal.TryParse(name[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    private static async Task<DateTime?> GetNextFireTimeAsync(IScheduler scheduler, JobKey key, CancellationToken cancellationToken)
    {
        try
        {
            var triggers = await scheduler.GetTriggersOfJob(key, cancellationToken);
            DateTime? next = null;
            foreach (var trigger in triggers)
            {
                var fireTime = trigger.GetNextFireTimeUtc()?.LocalDateTime;
                if (fireTime is not null && (next is null || fireTime < next))
                {
                    next = fireTime;
                }
            }

            return next;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>任务签名：只包含会影响「何时执行 / 怎么执行」的列。</summary>
    private static string BuildSignature(SysJob job) => string.Join(
        '\u001f',
        job.Code,
        job.Name,
        job.Cron,
        job.Url,
        job.HttpMethod,
        job.Params,
        job.Headers,
        job.AuthType.ToString(CultureInfo.InvariantCulture),
        job.AuthToken,
        job.AuthHeaderName,
        job.TimeoutSeconds.ToString(CultureInfo.InvariantCulture),
        job.RetryCount.ToString(CultureInfo.InvariantCulture));
}
