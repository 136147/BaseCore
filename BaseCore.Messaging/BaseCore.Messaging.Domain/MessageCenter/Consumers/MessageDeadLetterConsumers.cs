using System.Security.Cryptography;
using System.Text;
using LogHelper;
using Maomi.MQ;
using Maomi.MQ.Attributes;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 死信队列消费者的公共实现：把 <c>basecore.message.*.dlq</c> 里积压的消息交给
/// <see cref="IMessageDeadLetterHandler"/> 处理（默认实现发管理员告警邮件）。
/// </summary>
/// <remarks>
/// <para><b>为什么从轮询改成 push 消费者</b>（2026-11-15）：原来由 <c>MessageDeadLetterProcessor</c> 用
/// RabbitMQ.Client 的 <c>BasicGet</c> 每 10 秒轮询 7 条死信队列。RabbitMQ 官方文档（Consumers → Polling for
/// Individual Messages）明确不推荐 pull 轮询：空队列上是纯空转、没有 prefetch 背压、一条卡住的 SMTP 会把整轮
/// 串行拖住；而每个宿主副本都会各起一份轮询，ACK 前崩溃就是重投（重复告警）或 <c>Nack(requeue:false)</c> 无痕丢弃。
/// 换成 Maomi.MQ 的长连接消费者后：队列由 Maomi.MQ 声明并常驻消费、重投与重试节流交给 broker + Maomi 的重试策略，
/// 同一队列的多个副本是竞争消费（一条消息同时只投给一个副本），队列参数也只有一份来源
/// （<c>ConsumerBaseService.InitQueueAsync</c>：<c>durable=true / exclusive=false / autoDelete=false</c>）。</para>
/// <para><b>幂等</b>：死信告警的副作用是「发邮件」，重投会把同一封告警发两遍。处理成功后用
/// <see cref="MqInboxGuard.MarkCompletedAsync"/> 落一条 <c>SYS_MQ_INBOX</c> 完成标记
/// （messageId = 载荷内容的 SHA256，64 个字符，正好落在 <c>varchar(64)</c> 里），重投命中标记直接确认。
/// 这里<b>不用</b> <see cref="MqInboxGuard.TryBeginAsync"/> 那种「先抢占、后处理」：抢占行一旦写入，
/// 处理失败后的重投会被判成重复消息而直接丢弃，比重复告警更糟。</para>
/// <para><b>不静默丢</b>：重试耗尽后 <see cref="FallbackAsync"/> 明确 ACK，并写一条 error 文件日志
/// （带队列、租户、日志 ID、失败原因）；库里的 <c>SYS_MESSAGE_LOG</c> 状态 4 仍是可重试的记录，
/// 界面上的「重试」照旧可用。</para>
/// <para><b>注册方式</b>：每个死信队列一个子类（特性参数必须是编译期常量）。<c>AutoQueueDeclare = Enable</c>
/// 是显式写的——<c>Messaging:AutoQueueDeclare=false</c> 时死信队列也得能自动建出来，否则消费直接 404。</para>
/// </remarks>
public abstract class MessageDeadLetterConsumerBase : IConsumer<MessageDeadLetterPayload>
{
    /// <summary>处理失败的重试上限（只用于日志与幂等屏障状态；真正的重试节流在 Maomi.MQ 的重试策略里）。</summary>
    public const int MaxRetry = 3;

    private readonly MqInboxGuard _guard;
    private readonly IMessageDeadLetterHandler[] _handlers;
    private readonly ILogger _logger;

    /// <summary>构造。</summary>
    /// <param name="guard">消费端幂等屏障。</param>
    /// <param name="handlers">死信处理器集合（按 <see cref="IMessageDeadLetterHandler.Channel"/> 选专属实现，其余走兜底）。</param>
    /// <param name="logger">日志。</param>
    protected MessageDeadLetterConsumerBase(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger logger)
    {
        _guard = guard;
        _handlers = handlers.ToArray();
        _logger = logger;
    }

    /// <summary>本消费者订阅的死信队列名（幂等键里用它区分队列）。</summary>
    protected abstract string QueueName { get; }

    /// <summary>幂等屏障里登记的消费者标识：<c>dlq:{队列名}</c>，与正常队列的消费者互不干扰。</summary>
    private string InboxConsumer => "dlq:" + QueueName;

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader messageHeader, MessageDeadLetterPayload message)
    {
        if (message is null)
        {
            _logger.LogWarning(
                "[消息中心] 死信载荷为空，已忽略：queue={Queue} messageId={MessageId}",
                QueueName, messageHeader.Id);
            return;
        }

        var messageId = BuildMessageId(message);

        if (await _guard.IsCompletedAsync(InboxConsumer, messageId, message.TenantId))
        {
            _logger.LogInformation(
                "[消息中心] 死信已处理过（重复投递），直接确认：queue={Queue} tenant={Tenant} logs={LogIds}",
                QueueName, message.TenantId, string.Join(',', message.LogIds));
            return;
        }

        var handler = ResolveHandler(message.Channel);
        if (handler is null)
        {
            // 没有处理器说明部署时把兜底处理器也去掉了：消息就地确认，避免无限重投刷日志。
            _logger.LogWarning(
                "[消息中心] 死信没有可用的处理器：queue={Queue} channel={Channel} logs={LogIds}",
                QueueName, message.Channel, string.Join(',', message.LogIds));
            await _guard.MarkCompletedAsync(InboxConsumer, messageId, message.TenantId);
            return;
        }

        await handler.HandleAsync(message);
        await _guard.MarkCompletedAsync(InboxConsumer, messageId, message.TenantId);
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader messageHeader, Exception ex, int retryCount, MessageDeadLetterPayload message)
    {
        _logger.LogWarning(
            ex,
            "[消息中心] 死信处理失败（第 {RetryCount}/{MaxRetry} 次），等待 Maomi.MQ 重投：queue={Queue} tenant={Tenant} logs={LogIds}",
            retryCount,
            MaxRetry,
            QueueName,
            message?.TenantId,
            message is null ? string.Empty : string.Join(',', message.LogIds));

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ConsumerState> FallbackAsync(MessageHeader messageHeader, MessageDeadLetterPayload? message, Exception? ex)
    {
        var tenant = message?.TenantId;
        var logIds = message is null ? string.Empty : string.Join(',', message.LogIds);

        _logger.LogError(
            ex,
            "[消息中心] 死信重试耗尽，告警未送达，消息已确认并留痕：queue={Queue} tenant={Tenant} logs={LogIds}",
            QueueName, tenant, logIds);

        LogSaveHelper.LogSaveError(
            $"[降级] 消息中心死信处理失败（queue={QueueName}，tenant={tenant}，logs={logIds}，error={Truncate(ex?.Message)}）");

        // 明确 ACK：重投也不会成功（多半是模板/收件人/渠道配置问题），继续留在队列里只会每轮刷一遍错误日志。
        return Task.FromResult(ConsumerState.Ack);
    }

    private IMessageDeadLetterHandler? ResolveHandler(int channel)
        => _handlers.FirstOrDefault(x => x.Channel is not null && (int)x.Channel == channel)
           ?? _handlers.FirstOrDefault(x => x.Channel is null);

    /// <summary>幂等键：同一份载荷（同队列、同渠道、同租户、同日志、同入死信时间）只处理一次。</summary>
    private static string BuildMessageId(MessageDeadLetterPayload message)
    {
        var seed =
            $"{message.SourceQueue}|{message.Channel}|{message.TenantId}|" +
            $"{string.Join(',', message.LogIds)}|{message.DeadLetteredTime:O}|{message.Error}";

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
    }

    private static string Truncate(string? value)
        => value is { Length: > 500 } ? value[..500] : value ?? string.Empty;
}

/// <summary>分发队列（<c>basecore.message.dispatch.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.DispatchDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageDispatchDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageDispatchDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.DispatchDeadLetter;
}

/// <summary>站内信渠道（<c>basecore.message.internal.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.InternalDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageInternalDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageInternalDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.InternalDeadLetter;
}

/// <summary>企业微信渠道（<c>basecore.message.wecom.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.WeComDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageWeComDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageWeComDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.WeComDeadLetter;
}

/// <summary>飞书渠道（<c>basecore.message.feishu.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.FeishuDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageFeishuDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageFeishuDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.FeishuDeadLetter;
}

/// <summary>钉钉渠道（<c>basecore.message.dingtalk.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.DingTalkDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageDingTalkDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageDingTalkDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.DingTalkDeadLetter;
}

/// <summary>短信渠道（<c>basecore.message.sms.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.SmsDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageSmsDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageSmsDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.SmsDeadLetter;
}

/// <summary>邮件渠道（<c>basecore.message.email.dlq</c>）的死信消费者。</summary>
[Consumer(MessageQueueNames.EmailDeadLetter, Qos = 2, RetryFaildRequeue = true, AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable)]
public sealed class MessageEmailDeadLetterConsumer(MqInboxGuard guard, IEnumerable<IMessageDeadLetterHandler> handlers, ILogger<MessageEmailDeadLetterConsumer> logger)
    : MessageDeadLetterConsumerBase(guard, handlers, logger)
{
    /// <inheritdoc />
    protected override string QueueName => MessageQueueNames.EmailDeadLetter;
}
