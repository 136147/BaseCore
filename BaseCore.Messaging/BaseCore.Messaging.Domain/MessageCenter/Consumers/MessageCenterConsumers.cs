using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using LogHelper;
using Maomi.MQ.Attributes;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 分发消费者：先入队，再在这里解析订阅、渲染模板、写站内消息与发送日志，最后按渠道分流。
/// </summary>
/// <remarks>
/// 重试 3 次后进死信（分发自己的队列 <see cref="MessageQueueNames.DispatchDeadLetter"/>），并落本地文件日志、给租户管理员发邮件。
/// </remarks>
[Consumer(MessageQueueNames.Dispatch,
    Qos = 2,
    RetryFaildRequeue = true,
    BindExchange = MessageQueueNames.Exchange,
    ExchangeType = Maomi.MQ.ExchangeType.Direct,
    RoutingKey = MessageQueueNames.Dispatch)]
public sealed class MessageDispatchConsumer : IConsumer<OutboxMessage>
{
    /// <summary>消费端最多重试次数（与死信阈值一致）。</summary>
    public const int MaxRetry = 3;

    private readonly MqInboxGuard _guard;
    private readonly MessageDispatchService _dispatch;
    private readonly IMessageDeadLetterPublisher _deadLetter;
    private readonly ILogger<MessageDispatchConsumer> _logger;

    /// <summary>构造。</summary>
    public MessageDispatchConsumer(
        MqInboxGuard guard,
        MessageDispatchService dispatch,
        IMessageDeadLetterPublisher deadLetter,
        ILogger<MessageDispatchConsumer> logger)
    {
        _guard = guard;
        _dispatch = dispatch;
        _deadLetter = deadLetter;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader message, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;

        if (!await _guard.TryBeginAsync(MessageQueueNames.Dispatch, messageId, body?.TenantId))
        {
            _logger.LogDebug("[MessageCenter] 重复分发消息已跳过：messageId={MessageId}", messageId);
            return;
        }

        MessageDispatchPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MessageDispatchPayload>(body?.Payload ?? string.Empty);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "[MessageCenter] 分发消息载荷无法解析，已丢弃：messageId={MessageId}", messageId);
            LogSaveHelper.LogSaveError(ex, $"[降级] 消息中心分发载荷无法解析（messageId={messageId}）");
            await _guard.CompleteAsync(MessageQueueNames.Dispatch, messageId, body?.TenantId);
            return;
        }

        if (payload is null)
        {
            await _guard.CompleteAsync(MessageQueueNames.Dispatch, messageId, body?.TenantId);
            return;
        }

        if (string.IsNullOrWhiteSpace(payload.TenantId))
        {
            payload.TenantId = body?.TenantId ?? string.Empty;
        }

        await _dispatch.DispatchAsync(payload);
        await _guard.CompleteAsync(MessageQueueNames.Dispatch, messageId, payload.TenantId);
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, OutboxMessage body)
    {
        _logger.LogWarning(ex, "[MessageCenter] 分发消息第 {Retry} 次消费失败：messageId={MessageId}", retryCount, body?.MessageId ?? message.Id);
        return _guard.FailAsync(MessageQueueNames.Dispatch, body?.MessageId ?? message.Id, body?.TenantId, ex.Message, final: retryCount >= MaxRetry);
    }

    /// <inheritdoc />
    public async Task<ConsumerState> FallbackAsync(MessageHeader message, OutboxMessage? body, Exception? ex)
    {
        var messageId = body?.MessageId ?? message.Id;
        _logger.LogError(ex, "[MessageCenter] 分发消息重试耗尽，转入死信队列：messageId={MessageId}", messageId);

        try
        {
            var deadLetter = new MessageDeadLetterPayload
            {
                SourceQueue = MessageQueueNames.Dispatch,
                Channel = -1,
                TenantId = body?.TenantId,
                Error = Truncate(ex?.Message, 500),
                DeadLetteredTime = DateTime.Now
            };
            await _deadLetter.PublishAsync(MessageQueueNames.DispatchDeadLetter, deadLetter);
            LogSaveHelper.LogSaveError($"[消息中心死信] 分发失败（messageId={messageId}）：{ex?.Message}", body?.Payload ?? string.Empty);
        }
        catch (Exception publishEx)
        {
            _logger.LogError(publishEx, "[MessageCenter] 分发死信转投失败，改为落文件：messageId={MessageId}", messageId);
            LogSaveHelper.LogSaveError(publishEx, $"[降级] 消息中心分发死信转投失败（messageId={messageId}）：{body?.Payload}");
        }

        return ConsumerState.Ack;
    }

    private static string? Truncate(string? text, int maxLength)
        => string.IsNullOrEmpty(text) || text.Length <= maxLength ? text : text[..maxLength];
}

/// <summary>
/// 渠道消费者基类：一个渠道一条队列；每条消息是一批发送日志 ID，逐条发送并回写状态。
/// </summary>
/// <remarks>
/// 重试耗尽后：本批未发送的行置「死信」→ 转投**本渠道自己的**死信队列（<see cref="MessageQueueNames.DeadLetterOf"/>）→ 落文件日志，
/// 然后 ACK，避免毒消息无限占用消费位点。
/// 死信的后续处理（告警邮件等）统一在死信消费者（<see cref="MessageDeadLetterConsumerBase"/>）+ <see cref="IMessageDeadLetterHandler"/> 里，
/// 消费者不再自己发告警，否则自动死信会被告警两次。
/// </remarks>
public abstract class MessageChannelConsumerBase : IConsumer<OutboxMessage>
{
    /// <summary>消费端最多重试次数（按 MaomiMQ 重试次数 3 次后进死信）。</summary>
    public const int MaxRetry = 3;

    private readonly MqInboxGuard _guard;
    private readonly IMessageChannelFactory _factory;
    private readonly IMessageDeadLetterPublisher _deadLetter;
    private readonly IEnumerable<IMessagePushNotifier> _notifiers;
    private readonly ISqlSugarClient _db;
    private readonly ILogger _logger;

    /// <summary>构造。</summary>
    protected MessageChannelConsumerBase(
        MqInboxGuard guard,
        IMessageChannelFactory factory,
        IMessageDeadLetterPublisher deadLetter,
        IEnumerable<IMessagePushNotifier> notifiers,
        ISqlSugarClient db,
        ILogger logger)
    {
        _guard = guard;
        _factory = factory;
        _deadLetter = deadLetter;
        _notifiers = notifiers;
        _db = db;
        _logger = logger;
    }

    /// <summary>本消费者负责的渠道。</summary>
    protected abstract MessageChannelType Channel { get; }

    /// <summary>本消费者的队列名。</summary>
    protected string QueueName => MessageQueueNames.Of(Channel);

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader message, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;

        if (!await _guard.TryBeginAsync(QueueName, messageId, body?.TenantId))
        {
            _logger.LogDebug("[MessageCenter] 重复{Channel}消息已跳过：messageId={MessageId}", Channel, messageId);
            return;
        }

        MessageChannelBatch? batch;
        try
        {
            batch = JsonSerializer.Deserialize<MessageChannelBatch>(body?.Payload ?? string.Empty);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "[MessageCenter] {Channel}载荷无法解析，已丢弃：messageId={MessageId}", Channel, messageId);
            LogSaveHelper.LogSaveError(ex, $"[降级] 消息中心 {Channel} 载荷无法解析（messageId={messageId}）");
            await _guard.CompleteAsync(QueueName, messageId, body?.TenantId);
            return;
        }

        if (batch is null || batch.LogIds.Count == 0)
        {
            await _guard.CompleteAsync(QueueName, messageId, body?.TenantId);
            return;
        }

        var sender = _factory.Get(Channel);
        if (sender is null)
        {
            await MarkAsync(batch.LogIds, MessageLogStatus.Failed, $"渠道未实现：{Channel}");
            await _guard.CompleteAsync(QueueName, messageId, batch.TenantId);
            return;
        }

        var (enabled, config) = await MessageChannelConfigResolver.ResolveAsync(_db, batch.TenantId, Channel);
        if (!enabled)
        {
            await MarkAsync(batch.LogIds, MessageLogStatus.Failed, $"渠道未启用或未配置：{Channel}");
            await _guard.CompleteAsync(QueueName, messageId, batch.TenantId);
            return;
        }

        var logs = await _db.Queryable<SysMessageLog>()
            .Where(x => batch.LogIds.Contains(x.Id)
                        && x.Status != (int)MessageLogStatus.Sent
                        && x.Status != (int)MessageLogStatus.Dead)
            .ToListAsync();

        string? lastError = null;
        var failed = 0;

        foreach (var log in logs)
        {
            await _db.Updateable<SysMessageLog>()
                .SetColumns(it => new SysMessageLog { Status = (int)MessageLogStatus.Sending })
                .Where(it => it.Id == log.Id)
                .ExecuteCommandAsync();

            var user = await _db.Queryable<SysUser>().Where(x => x.Id == log.ReceiverId).FirstAsync();
            var context = new MessageSendContext
            {
                TenantId = batch.TenantId,
                ReceiverId = log.ReceiverId,
                ReceiverName = log.ReceiverName ?? user?.NickName ?? user?.UserName,
                ReceiverAddress = log.ReceiverAddress ?? (Channel == MessageChannelType.Email ? user?.Email : user?.Phone),
                Title = "系统通知",
                Content = null,
                MessageId = log.MessageId,
                Channel = (int)Channel,
                Config = config
            };

            // 标题/正文：站内信直接从 SYS_MESSAGE 取；其它渠道日志里没存正文，按消息行补。
            if (log.MessageId > 0)
            {
                var sysMessage = await _db.Queryable<SysMessage>().Where(x => x.Id == log.MessageId).FirstAsync();
                if (sysMessage is not null)
                {
                    context.Title = sysMessage.Title;
                    context.Content = sysMessage.Content;
                    context.LinkPath = sysMessage.LinkPath;
                    context.LinkQuery = sysMessage.LinkQuery;
                }
            }

            // 站内信在本系统里读，不需要自报家门；邮件/短信/企业微信/飞书/钉钉的收件人在自己的邮箱、手机、群里
            // 只看到「有要审核的新增租户 xxx」，必须补上系统名称与署名（见 MessageCenterBranding）。
            if (Channel != MessageChannelType.Internal)
            {
                var (systemName, systemFooter) = await MessageCenterBranding.ResolveAsync(_db, batch.TenantId);
                context.Title = MessageCenterBranding.DecorateTitle(systemName, context.Title);
                context.Content = MessageCenterBranding.DecorateContent(
                    systemName,
                    systemFooter,
                    context.Content,
                    Channel == MessageChannelType.Email,
                    !string.IsNullOrWhiteSpace(context.LinkPath));
            }

            // 收件人没有该渠道的地址（邮箱 / 手机号）：属于「重试也不会成功」的前置条件，
            // 直接记「异常」跳过，不计数、不抛异常 —— 否则会白重试 3 次后进死信，再触发一封管理员告警邮件。
            // 派发时已经拦过一道（MessageDispatchService），这里兜的是历史遗留的日志行。
            if (Channel is MessageChannelType.Email or MessageChannelType.Sms
                && string.IsNullOrWhiteSpace(context.ReceiverAddress))
            {
                await _db.Updateable<SysMessageLog>()
                    .SetColumns(it => new SysMessageLog
                    {
                        Status = (int)MessageLogStatus.Failed,
                        LastError = Channel == MessageChannelType.Email
                            ? "收件人未配置有效邮箱，已跳过发送（不会重试）"
                            : "收件人未配置手机号，已跳过发送（不会重试）"
                    })
                    .Where(it => it.Id == log.Id)
                    .ExecuteCommandAsync();
                continue;
            }

            MessageSendOutcome outcome;
            try
            {
                outcome = await sender.SendAsync(context);
            }
            catch (Exception ex)
            {
                outcome = MessageSendOutcome.Fail(ex.Message);
            }

            if (outcome.Success)
            {
                await _db.Updateable<SysMessageLog>()
                    .SetColumns(it => new SysMessageLog
                    {
                        Status = (int)MessageLogStatus.Sent,
                        SendTime = DateTime.Now,
                        ExternalId = outcome.ExternalId,
                        LastError = string.Empty
                    })
                    .Where(it => it.Id == log.Id)
                    .ExecuteCommandAsync();

                if (Channel == MessageChannelType.Internal)
                {
                    await PushAsync(batch.TenantId, log);
                }
            }
            else
            {
                failed++;
                lastError = outcome.Error;
                await _db.Updateable<SysMessageLog>()
                    .SetColumns(it => new SysMessageLog
                    {
                        Status = (int)MessageLogStatus.Failed,
                        LastError = Truncate(outcome.Error, 500),
                        RetryCount = log.RetryCount + 1,
                        NextRetryTime = DateTime.Now
                    })
                    .Where(it => it.Id == log.Id)
                    .ExecuteCommandAsync();
            }
        }

        if (failed > 0)
        {
            throw new InvalidOperationException($"{Channel} 渠道有 {failed} 条发送失败：{lastError}");
        }

        await _guard.CompleteAsync(QueueName, messageId, batch.TenantId);
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, OutboxMessage body)
    {
        _logger.LogWarning(ex, "[MessageCenter] {Channel} 消息第 {Retry} 次消费失败：messageId={MessageId}", Channel, retryCount, body?.MessageId ?? message.Id);
        return _guard.FailAsync(QueueName, body?.MessageId ?? message.Id, body?.TenantId, ex.Message, final: retryCount >= MaxRetry);
    }

    /// <inheritdoc />
    public async Task<ConsumerState> FallbackAsync(MessageHeader message, OutboxMessage? body, Exception? ex)
    {
        var messageId = body?.MessageId ?? message.Id;
        _logger.LogError(ex, "[MessageCenter] {Channel} 消息重试耗尽，转入死信队列：messageId={MessageId}", Channel, messageId);

        MessageChannelBatch? batch = null;
        try
        {
            batch = JsonSerializer.Deserialize<MessageChannelBatch>(body?.Payload ?? string.Empty);
        }
        catch (JsonException)
        {
            // 载荷坏了也要把死信投出去，下面只带错误信息。
        }

        try
        {
            if (batch is not null && batch.LogIds.Count > 0)
            {
                // 表达式树里不能出现空传播运算符（CS8072），先算好值再进 SetColumns。
                var lastError = Truncate(ex?.Message, 500);
                await _db.Updateable<SysMessageLog>()
                    .SetColumns(it => new SysMessageLog
                    {
                        Status = (int)MessageLogStatus.Dead,
                        LastError = lastError
                    })
                    .Where(it => batch.LogIds.Contains(it.Id) && it.Status != (int)MessageLogStatus.Sent)
                    .ExecuteCommandAsync();

                // 告警邮件不在这里发：死信队列的死信消费者（MessageDeadLetterConsumerBase 子类）统一处理并走
                // IMessageDeadLetterHandler（默认给管理员发邮件）。在这里再发一次就是两封重复邮件。
            }

            var deadLetter = new MessageDeadLetterPayload
            {
                SourceQueue = QueueName,
                Channel = (int)Channel,
                TenantId = batch?.TenantId ?? body?.TenantId,
                LogIds = batch?.LogIds ?? [],
                Error = Truncate(ex?.Message, 500),
                DeadLetteredTime = DateTime.Now
            };

            await _deadLetter.PublishAsync(MessageQueueNames.DeadLetterOf(Channel), deadLetter);
            LogSaveHelper.LogSaveError($"[消息中心死信] {Channel} 渠道发送失败（messageId={messageId}）：{ex?.Message}", body?.Payload ?? string.Empty);
        }
        catch (Exception deadEx)
        {
            _logger.LogError(deadEx, "[MessageCenter] {Channel} 转投死信失败，改为落文件：messageId={MessageId}", Channel, messageId);
            LogSaveHelper.LogSaveError(deadEx, $"[降级] 消息中心 {Channel} 死信转投失败（messageId={messageId}）：{body?.Payload}");
        }

        return ConsumerState.Ack;
    }

    private async Task PushAsync(string tenantId, SysMessageLog log)
    {
        var sysMessage = await _db.Queryable<SysMessage>().Where(x => x.Id == log.MessageId).FirstAsync();
        if (sysMessage is null)
        {
            return;
        }

        var unreadCount = await _db.Queryable<SysMessage>()
            .Where(x => x.ReceiverId == log.ReceiverId && !x.IsRead)
            .CountAsync();

        var payload = new MessagePushPayload
        {
            MessageId = sysMessage.Id,
            SenderName = string.IsNullOrWhiteSpace(sysMessage.SenderName) ? "系统" : sysMessage.SenderName,
            Title = sysMessage.Title,
            Content = sysMessage.Content,
            LinkPath = sysMessage.LinkPath,
            LinkQuery = sysMessage.LinkQuery,
            UnreadCount = unreadCount
        };

        foreach (var notifier in _notifiers)
        {
            try
            {
                await notifier.PushAsync(tenantId, log.ReceiverId, payload);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MessageCenter] 站内消息实时推送失败（消息已落库）：receiver={ReceiverId}", log.ReceiverId);
            }
        }
    }

    private async Task MarkAsync(List<decimal> logIds, MessageLogStatus status, string reason)
    {
        await _db.Updateable<SysMessageLog>()
            .SetColumns(it => new SysMessageLog { Status = (int)status, LastError = Truncate(reason, 500) })
            .Where(it => logIds.Contains(it.Id) && it.Status != (int)MessageLogStatus.Sent)
            .ExecuteCommandAsync();
    }

    private static string? Truncate(string? text, int maxLength)
        => string.IsNullOrEmpty(text) || text.Length <= maxLength ? text : text[..maxLength];
}

/// <summary>站内信队列消费者（落库后推 SignalR，前端顶栏实时出现未读）。</summary>
[Consumer(MessageQueueNames.Internal, Qos = 4, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.Internal)]
public sealed class MessageInternalConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageInternalConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.Internal;
}

/// <summary>企业微信队列消费者。</summary>
[Consumer(MessageQueueNames.WeCom, Qos = 2, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.WeCom)]
public sealed class MessageWeComConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageWeComConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.WeCom;
}

/// <summary>飞书队列消费者。</summary>
[Consumer(MessageQueueNames.Feishu, Qos = 2, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.Feishu)]
public sealed class MessageFeishuConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageFeishuConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.Feishu;
}

/// <summary>钉钉队列消费者。</summary>
[Consumer(MessageQueueNames.DingTalk, Qos = 2, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.DingTalk)]
public sealed class MessageDingTalkConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageDingTalkConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.DingTalk;
}

/// <summary>短信队列消费者。</summary>
[Consumer(MessageQueueNames.Sms, Qos = 2, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.Sms)]
public sealed class MessageSmsConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageSmsConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.Sms;
}

/// <summary>邮件队列消费者。</summary>
[Consumer(MessageQueueNames.Email, Qos = 2, RetryFaildRequeue = true, BindExchange = MessageQueueNames.Exchange, ExchangeType = Maomi.MQ.ExchangeType.Direct, RoutingKey = MessageQueueNames.Email)]
public sealed class MessageEmailConsumer(MqInboxGuard guard, IMessageChannelFactory factory, IMessageDeadLetterPublisher deadLetter, IEnumerable<IMessagePushNotifier> notifiers, ISqlSugarClient db, ILogger<MessageEmailConsumer> logger)
    : MessageChannelConsumerBase(guard, factory, deadLetter, notifiers, db, logger)
{
    /// <inheritdoc />
    protected override MessageChannelType Channel => MessageChannelType.Email;
}
