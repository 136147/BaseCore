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
    private readonly DirectDbLogWriter _fallback;
    private readonly ILogger<MqLogWriter> _logger;

    /// <summary>构造。</summary>
    public MqLogWriter(DirectDbLogWriter fallback, ILogger<MqLogWriter> logger)
    {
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
            await ResolveOutbox().EnqueueAsync(LogQueueNames.Log, message, cancellationToken: cancellationToken);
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

    /// <summary>
    /// 取当前请求作用域的发件箱写入器（<see cref="IOutboxPublisher"/> 是 Scoped：它注入的
    /// <c>ISqlSugarClient</c> 必须是本次请求的那一份，才能与业务写库共用事务）。
    /// </summary>
    /// <remarks>
    /// 本类由 <c>ISystemLogWriter</c> 以单例登记（过滤器从根容器解析它），所以**不能**在构造函数里
    /// 注入 Scoped 的 <see cref="IOutboxPublisher"/>：那是俘虏依赖，开 <c>ValidateScopes</c>（Development）
    /// 时启动直接抛 <c>Cannot consume scoped service ... from singleton</c>，生产环境则会退化成
    /// 全局共用一条 SqlSugarClient（并发/事务串味）。因此每次写入时按请求作用域现取；
    /// 拿不到请求作用域就抛下去，由上面的 catch 走直写库兜底。
    /// </remarks>
    private static IOutboxPublisher ResolveOutbox()
        => ServiceResolver.GetFromRequestScope<IOutboxPublisher>()
           ?? throw new InvalidOperationException(
               "日志队列写入需要 HTTP 请求作用域：发件箱要用本次请求的数据库客户端与业务写库共用事务。");
}
