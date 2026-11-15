using System.Diagnostics;
using BaseCore.Core.Logging.SystemLog;
using LogHelper;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 任务执行日志写入器（消息队列版）：把日志行进 <c>SYS_OUTBOX</c>，由派发器投到
/// <see cref="JobLogQueueNames.Log"/>，消费者异步写 <c>SYS_JOB_LOG</c>。
/// </summary>
/// <remarks>
/// <para>
/// 装配期由 <c>AddBaseCoreMessaging()</c> 替换掉默认的 <see cref="DirectDbJobLogWriter"/>，
/// <c>UiJobReportController</c> 对此无感知。
/// </para>
/// <para>
/// 降级链与系统日志一致：入队失败 → 直写数据库 → 再失败落文件日志，绝不让日志问题冒泡到回传接口。
/// </para>
/// </remarks>
public sealed class MqJobLogWriter : IJobLogWriter
{
    private readonly DirectDbJobLogWriter _fallback;
    private readonly ILogger<MqJobLogWriter> _logger;

    /// <summary>构造。</summary>
    public MqJobLogWriter(DirectDbJobLogWriter fallback, ILogger<MqJobLogWriter> logger)
    {
        _fallback = fallback;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task WriteAsync(SysJobLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);

        try
        {
            await ResolveOutbox().EnqueueAsync(
                JobLogQueueNames.Log,
                new JobLogMessage { Log = log, TraceId = Activity.Current?.Id },
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[JobLogQueue] 任务日志入队失败（jobId={JobId}，code={JobCode}），回落直写数据库", log.JobId, log.JobCode);

            try
            {
                await _fallback.WriteAsync(log, cancellationToken);
            }
            catch (Exception fallbackEx)
            {
                LogSaveHelper.LogSaveError(fallbackEx, "[降级] 任务日志既未入队也未能直写数据库");
            }
        }
    }

    /// <summary>
    /// 取当前请求作用域的发件箱写入器（<see cref="IOutboxPublisher"/> 是 Scoped：它注入的
    /// <c>ISqlSugarClient</c> 必须是本次请求的那一份，才能与业务写库共用事务）。
    /// </summary>
    /// <remarks>
    /// 本类以单例登记（<c>IJobLogWriter</c>），构造函数里注入 Scoped 的 <see cref="IOutboxPublisher"/>
    /// 会形成俘虏依赖：Development 下开 <c>ValidateScopes</c> 启动即抛，生产环境则全局共用一条
    /// SqlSugarClient。所以每次写入按请求作用域现取；取不到就抛下去，由 catch 走直写兜底。
    /// </remarks>
    private static IOutboxPublisher ResolveOutbox()
        => ServiceResolver.GetFromRequestScope<IOutboxPublisher>()
           ?? throw new InvalidOperationException(
               "任务日志队列写入需要 HTTP 请求作用域：发件箱要用本次请求的数据库客户端与业务写库共用事务。");
}
