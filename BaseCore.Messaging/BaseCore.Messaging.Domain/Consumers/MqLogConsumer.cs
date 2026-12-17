using System.Text.Json;
using BaseCore.DBCore.Method;
using LogHelper;
using Maomi.MQ.Attributes;
using RabbitMQ.Client;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 通用日志消费者：把 <see cref="LogQueueNames.Log"/> 队列里的日志消息落库。
/// </summary>
/// <remarks>
/// <para>
/// 用一条队列承载两种日志（操作日志 / 接口访问日志），按 <see cref="LogMessage.Kind"/> 分流写各自的表。
/// 消息里的实体 ID 在生产端已生成，这里直接 INSERT，最后一步再 <c>CompleteAsync</c>，
/// 保证「重复投递不会写两条」（inbox 唯一索引 + 完成标记）。
/// </para>
/// <para>
/// 幂等 key 用 <c>(consumer, messageId, tenantId)</c>：同一条 outbox 消息被重复派发时会被
/// <see cref="MqInboxGuard"/> 挡住；不同租户的同名消息 ID 互不影响。
/// </para>
/// <para>
/// 失败处理：可重试异常直接抛出（Maomi.MQ 按 <see cref="RetryFaildRequeue"/> 重投），
/// 重试耗尽进 <see cref="FallbackAsync"/> → 显式转投死信队列，然后 ACK，避免毒消息无限占用消费位点。
/// </para>
/// </remarks>
[Consumer(LogQueueNames.Log, Qos = 4, RetryFaildRequeue = true)]
public sealed class MqLogConsumer : IConsumer<OutboxMessage>
{
    /// <summary>消费端最多重试次数（与死信阈值一致，超过就转死信）。</summary>
    public const int MaxRetry = 5;

    /// <summary>不修改任何 AMQP 属性的空配置（Maomi.MQ 的该参数是非空委托）。</summary>
    private static readonly Action<BasicProperties> NoProperties = _ => { };

    private readonly MqInboxGuard _guard;
    private readonly IMessagePublisher _publisher;
    private readonly ILogger<MqLogConsumer> _logger;

    /// <summary>构造。</summary>
    public MqLogConsumer(MqInboxGuard guard, IMessagePublisher publisher, ILogger<MqLogConsumer> logger)
    {
        _guard = guard;
        _publisher = publisher;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader message, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;

        if (!await _guard.TryBeginAsync(LogQueueNames.Log, messageId, body?.TenantId))
        {
            _logger.LogDebug("[LogQueue] 重复日志消息已跳过：messageId={MessageId}", messageId);
            return;
        }

        LogMessage? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LogMessage>(body?.Payload ?? string.Empty);
        }
        catch (JsonException ex)
        {
            // 载荷坏了重试多少次都坏：标记完成并丢弃，原文留文件日志便于人工找回。
            _logger.LogError(ex, "[LogQueue] 日志消息载荷无法解析，已丢弃：messageId={MessageId}", messageId);
            LogSaveHelper.LogSaveError(ex, $"[降级] 日志消息载荷无法解析（messageId={messageId}）");
            await _guard.CompleteAsync(LogQueueNames.Log, messageId, body?.TenantId);
            return;
        }

        if (payload is null)
        {
            await _guard.CompleteAsync(LogQueueNames.Log, messageId, body?.TenantId);
            return;
        }

        using var db = ConnInit.GetDbNew();

        switch (payload.Kind)
        {
            case LogMessageKinds.Operation when payload.Operation is not null:
                await db.Insertable(payload.Operation).ExecuteCommandAsync();
                break;

            case LogMessageKinds.Access when payload.Access is not null:
                await db.Insertable(payload.Access).ExecuteCommandAsync();
                break;

            default:
                _logger.LogWarning("[LogQueue] 日志消息缺少实体载荷，已丢弃：kind={Kind} messageId={MessageId}", payload.Kind, messageId);
                break;
        }

        await _guard.CompleteAsync(LogQueueNames.Log, messageId, body?.TenantId);
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, OutboxMessage body)
    {
        _logger.LogWarning(ex, "[LogQueue] 日志消息第 {Retry} 次消费失败：messageId={MessageId}", retryCount, body?.MessageId ?? message.Id);

        return _guard.FailAsync(LogQueueNames.Log, body?.MessageId ?? message.Id, body?.TenantId, ex.Message, final: retryCount >= MaxRetry);
    }

    /// <inheritdoc />
    public async Task<ConsumerState> FallbackAsync(MessageHeader message, OutboxMessage? body, Exception? ex)
    {
        var messageId = body?.MessageId ?? message.Id;
        _logger.LogError(ex, "[LogQueue] 日志消息重试耗尽，转入死信队列 {Queue}：messageId={MessageId}", LogQueueNames.DeadLetter, messageId);

        try
        {
            var deadLetter = new LogDeadLetterMessage
            {
                SourceQueue = LogQueueNames.Log,
                MessageId = messageId,
                MessageType = body?.MessageType,
                TenantId = body?.TenantId,
                Payload = body?.Payload,
                Error = Truncate(ex?.Message, 500),
                DeadLetteredTime = DateTime.Now
            };

            // 死信走默认交换机（空）+ routingKey=死信队列名；两个名字都要过名字空间，否则会投到别的部署的队列上。
            await _publisher.PublishAsync(MqNaming.Exchange(LogQueueNames.DeadLetterExchange), MqNaming.RoutingKey(LogQueueNames.DeadLetterRoutingKey), deadLetter, NoProperties, CancellationToken.None);
        }
        catch (Exception publishEx)
        {
            // 死信也发不出去（例如 MQ 整段不可用）：至少把原始载荷留在文件里。
            _logger.LogError(publishEx, "[LogQueue] 转投死信失败，改为落文件：messageId={MessageId}", messageId);
            LogSaveHelper.LogSaveError(publishEx, $"[降级] 日志消息转投死信失败（messageId={messageId}）：{body?.Payload}");
        }

        // 无论如何都 ACK：继续 NACK 只会让同一条毒消息反复占住队列。
        return ConsumerState.Ack;
    }

    private static string? Truncate(string? text, int maxLength)
        => string.IsNullOrEmpty(text) || text.Length <= maxLength ? text : text[..maxLength];
}
