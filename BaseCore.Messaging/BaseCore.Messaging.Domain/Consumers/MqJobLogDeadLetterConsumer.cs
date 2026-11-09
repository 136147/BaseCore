using System.Text.Json;
using LogHelper;
using Maomi.MQ;
using Maomi.MQ.Attributes;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 任务日志死信消费者：把 <see cref="JobLogQueueNames.DeadLetter"/> 里的消息落到文件日志。
/// </summary>
/// <remarks>
/// <para>
/// 与系统日志死信（<see cref="MqLogDeadLetterConsumer"/>）同一策略：<b>不在这里重试落库</b>。
/// 消息之所以进死信，前提就是 <c>SYS_JOB_LOG</c> 写不进去（库不可用 / 表结构不对），
/// 再 INSERT 一次只会把死信消费者一起拖垮。
/// </para>
/// <para>
/// 落地位置：<c>Data/logs</c> 下带 <c>[死信]</c> 前缀的日志行，内容是整条 <see cref="JobLogMessage"/> 的 JSON，
/// 人工补数时照着还原即可；同时也看 RabbitMQ 管控台里死信队列的堆积量。
/// </para>
/// </remarks>
[Consumer(JobLogQueueNames.DeadLetter, Qos = 2, RetryFaildRequeue = false)]
public sealed class MqJobLogDeadLetterConsumer(ILogger<MqJobLogDeadLetterConsumer> logger) : IConsumer<JobLogDeadLetterMessage>
{
    /// <inheritdoc />
    public Task ExecuteAsync(MessageHeader message, JobLogDeadLetterMessage body)
    {
        if (body is null)
        {
            logger.LogWarning("[死信] 收到空的任务日志死信消息（id={MessageId}）", message.Id);
            return Task.CompletedTask;
        }

        string json;
        try
        {
            json = JsonSerializer.Serialize(body);
        }
        catch (Exception ex)
        {
            json = $"序列化失败：{ex.Message}";
        }

        logger.LogError(
            "[死信] 任务日志落库失败已转入死信队列：messageId={MessageId}，租户={TenantId}，错误={Error}",
            body.MessageId,
            body.TenantId,
            body.Error);

        LogSaveHelper.LogSaveError($"[死信] 任务日志落库失败（messageId={body.MessageId}，来源 {body.SourceQueue}，错误：{body.Error}）", json);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task FaildAsync(MessageHeader message, Exception ex, int retryCount, JobLogDeadLetterMessage body)
    {
        // 死信消费者本身不重试落库（见类注释），失败只留痕。
        logger.LogError(ex, "[死信] 任务日志死信落文件失败（第 {Retry} 次，id={MessageId}）", retryCount, message.Id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ConsumerState> FallbackAsync(MessageHeader message, JobLogDeadLetterMessage? body, Exception? ex)
    {
        logger.LogError(ex, "[死信] 任务日志死信消费失败（id={MessageId}），已丢弃", message.Id);
        return Task.FromResult(ConsumerState.Ack);
    }
}
