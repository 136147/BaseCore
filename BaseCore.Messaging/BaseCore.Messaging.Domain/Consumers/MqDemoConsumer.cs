using System.Text.Json;
using Maomi.MQ.Attributes;
using Microsoft.Extensions.Options;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 演示消费者：订阅 <c>basecore.demo</c>，把收到的 <see cref="OutboxMessage"/> 记入幂等屏障并打日志。
/// </summary>
/// <remarks>
/// <para>它同时是「消费端怎么写」的样板：① 先过 inbox 幂等；② 业务逻辑；③ 成功标记完成。
/// 真实业务消费者照抄这三个步骤，把「业务逻辑」换掉即可。</para>
/// <para>队列名必须是编译期常量（特性参数限制），所以写在 <see cref="QueueName"/> 上；
/// 想换队列就改这一处常量（同时改发件箱投递时的队列名）。</para>
/// </remarks>
[Consumer(QueueName, Qos = 1, RetryFaildRequeue = true)]
public sealed class MqDemoConsumer : IConsumer<OutboxMessage>
{
    /// <summary>演示队列名。</summary>
    public const string QueueName = "basecore.demo";

    private readonly MqInboxGuard _guard;
    private readonly ILogger<MqDemoConsumer> _logger;
    private readonly DemoConsumerOptions _options;

    /// <summary>构造。</summary>
    public MqDemoConsumer(MqInboxGuard guard, ILogger<MqDemoConsumer> logger, IOptions<MessagingOptions> options)
    {
        _guard = guard;
        _logger = logger;
        _options = options.Value.Demo;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader message, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body.MessageId;

        if (!await _guard.TryBeginAsync(QueueName, messageId, body?.TenantId))
        {
            _logger.LogInformation("[MQ] 重复消息已跳过（SYS_MQ_INBOX 幂等）：messageId={MessageId}", messageId);
            return;
        }

        try
        {
            if (_options.SimulateWorkMilliseconds > 0)
            {
                await Task.Delay(_options.SimulateWorkMilliseconds);
            }

            var payloadPreview = body?.Payload ?? string.Empty;
            if (payloadPreview.Length > 200)
            {
                payloadPreview = payloadPreview[..200] + "…";
            }

            _logger.LogInformation(
                "[MQ] 收到演示消息：messageId={MessageId} type={MessageType} tenant={TenantId} payload={Payload}",
                messageId,
                body?.MessageType,
                body?.TenantId,
                payloadPreview);

            // 演示：把 Payload 反序列化一次，证明信封里的业务载荷能被还原（真实消费者在这里做业务）。
            if (!string.IsNullOrWhiteSpace(body?.MessageType) && body.MessageType.EndsWith(nameof(DemoEvent), StringComparison.Ordinal))
            {
                var demo = JsonSerializer.Deserialize<DemoEvent>(body.Payload);
                _logger.LogInformation("[MQ] 演示事件内容：text={Text} number={Number} sentAt={SentAt}", demo?.Text, demo?.Number, demo?.SentAt);
            }

            await _guard.CompleteAsync(QueueName, messageId, body?.TenantId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[MQ] 演示消息处理失败：messageId={MessageId}", messageId);
            throw;
        }
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, OutboxMessage body)
    {
        _logger.LogWarning(ex, "[MQ] 演示消息第 {Retry} 次重试失败：messageId={MessageId}", retryCount, body?.MessageId ?? message.Id);
        return _guard.FailAsync(QueueName, body?.MessageId ?? message.Id, body?.TenantId, ex.Message, final: retryCount >= 5);
    }

    /// <inheritdoc />
    public Task<ConsumerState> FallbackAsync(MessageHeader message, OutboxMessage? body, Exception? ex)
    {
        // 兜底：重试耗尽后交给死信（本演示未配置死信交换器，直接确认丢弃并留痕）。
        _logger.LogError(ex, "[MQ] 演示消息重试耗尽，放弃：messageId={MessageId}", body?.MessageId ?? message.Id);
        return Task.FromResult(ConsumerState.Ack);
    }
}
