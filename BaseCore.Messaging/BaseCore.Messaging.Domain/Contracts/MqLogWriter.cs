using System.Diagnostics;
using BaseCore.Core.Logging.SystemLog;
using LogHelper;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 日志写入器（消息队列版）：把日志投进发件箱，由后台派发到 <see cref="LogQueueNames.Log"/>，消费者异步落库。
/// </summary>
/// <remarks>
/// <para>
/// 装配期由 <c>AddBaseCoreMessaging()</c> 替换掉默认的 <see cref="DirectDbLogWriter"/>，
/// 过滤器（<c>OperationLogFilter</c> / <c>ApiAccessLogFilter</c>）对此无感知。
/// </para>
/// <para>
/// 两条路径保证日志不丢：
/// </para>
/// <list type="number">
/// <item>正常：只写一行 <c>SYS_OUTBOX</c>（极快，且与业务写入同一请求作用域），投递与落库都在后台完成；</item>
/// <item>降级：连发件箱都写不进去（库不可用/表缺失）时，转直写一次；直写也失败就打到文件日志，
/// 绝不让日志问题冒泡到业务接口。</item>
/// </list>
/// <para>
/// 为什么不直接 <c>publisher.PublishAsync</c>：RabbitMQ 不可用时发送会抛异常/超时，把接口一起拖慢；
/// 发件箱把「一定发出去」交给数据库行，MQ 恢复后自动补发（见 <c>OutboxDispatcher</c>）。
/// </para>
/// </remarks>
public sealed class MqLogWriter : ISystemLogWriter
{
    private readonly IOutboxPublisher _outbox;
    private readonly DirectDbLogWriter _fallback;
    private readonly ILogger<MqLogWriter> _logger;

    /// <summary>构造。</summary>
    public MqLogWriter(IOutboxPublisher outbox, DirectDbLogWriter fallback, ILogger<MqLogWriter> logger)
    {
        _outbox = outbox;
        _fallback = fallback;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task WriteOperationLogAsync(SysOperationLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);

        return EnqueueAsync(
            new LogMessage { Kind = LogMessageKinds.Operation, Operation = log, TraceId = Activity.Current?.Id },
            () => _fallback.WriteOperationLogAsync(log, cancellationToken),
            $"[LogQueue] 操作日志入队失败（{log.Controller}.{log.Action}），回落直写数据库",
            cancellationToken);
    }

    /// <inheritdoc />
    public Task WriteAccessLogAsync(ApiAccessLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);

        return EnqueueAsync(
            new LogMessage { Kind = LogMessageKinds.Access, Access = log, TraceId = Activity.Current?.Id },
            () => _fallback.WriteAccessLogAsync(log, cancellationToken),
            $"[LogQueue] 接口访问日志入队失败（{log.Method} {log.Path}），回落直写数据库",
            cancellationToken);
    }

    private async Task EnqueueAsync(LogMessage message, Func<Task> fallback, string fallbackReason, CancellationToken cancellationToken)
    {
        try
        {
            await _outbox.EnqueueAsync(LogQueueNames.Log, message, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Reason}", fallbackReason);

            try
            {
                await fallback();
            }
            catch (Exception fallbackEx)
            {
                // 队列和库同时不可用：只能留文件日志，且仍然不影响业务接口。
                LogSaveHelper.LogSaveError(fallbackEx, "[降级] 日志既未入队也未能直写数据库");
            }
        }
    }
}
