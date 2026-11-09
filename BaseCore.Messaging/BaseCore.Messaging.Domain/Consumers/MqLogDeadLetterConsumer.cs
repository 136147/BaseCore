using System.Text.Json;
using LogHelper;
using Maomi.MQ.Attributes;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 死信消费者：把 <see cref="LogQueueNames.DeadLetter"/> 队列里的失败日志消息落到文件日志。
/// </summary>
/// <remarks>
/// <para>
/// 为什么不在这里重试落库：消息进死信的前提就是「库写不进去」（连接断、表结构不对、磁盘满），
/// 再 INSERT 一次大概率还是失败，反而会把死信消费者也拖垮。所以这里只做两件事：
/// 落文件（<c>LogSaveHelper</c> 的文本队列）并 ACK，把「人工补数」的决定权留给人。
/// </para>
/// <para>
/// 排查方式：看 <c>Data/logs</c> 下当日错误日志里 <c>[死信]</c> 关键字，整行 JSON 可直接还原成
/// <c>LogMessage</c>，手工补库或直接丢弃。队列里堆积量看 RabbitMQ 管控台的 <c>basecore.log.dlq</c>。
/// </para>
/// </remarks>
[Consumer(LogQueueNames.DeadLetter, Qos = 2, RetryFaildRequeue = false)]
public sealed class MqLogDeadLetterConsumer : IConsumer<LogDeadLetterMessage>
{
    private readonly ILogger<MqLogDeadLetterConsumer> _logger;

    /// <summary>构造。</summary>
    public MqLogDeadLetterConsumer(ILogger<MqLogDeadLetterConsumer> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task ExecuteAsync(MessageHeader message, LogDeadLetterMessage body)
    {
        if (body is null)
        {
            _logger.LogWarning("[死信] 收到空载荷，忽略：messageId={MessageId}", message.Id);
            return Task.CompletedTask;
        }

        var messageId = string.IsNullOrWhiteSpace(body.MessageId) ? message.Id : body.MessageId!;

        string json;
        try
        {
            json = JsonSerializer.Serialize(body);
        }
        catch (Exception ex)
        {
            json = $"序列化失败：{ex.Message}";
        }

        _logger.LogError(
            "[死信] 日志消息落库失败已转入死信队列：messageId={MessageId} tenant={TenantId} source={SourceQueue} error={Error}",
            messageId, body.TenantId, body.SourceQueue, body.Error);

        LogSaveHelper.LogSaveError($"[死信] 日志消息落库失败（messageId={messageId}，来源 {body.SourceQueue}，错误：{body.Error}）", json);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, LogDeadLetterMessage body)
    {
        _logger.LogWarning(ex, "[死信] 死信消息第 {Retry} 次处理失败：messageId={MessageId}", retryCount, body?.MessageId ?? message.Id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ConsumerState> FallbackAsync(MessageHeader message, LogDeadLetterMessage? body, Exception? ex)
    {
        _logger.LogError(ex, "[死信] 死信消息重试耗尽，放弃：messageId={MessageId}", body?.MessageId ?? message.Id);
        return Task.FromResult(ConsumerState.Ack);
    }
}
