using System.Text.Json;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using Maomi.MQ;
using Maomi.MQ.Attributes;
using RabbitMQ.Client;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 任务执行日志消费者：把 <see cref="JobLogQueueNames.Log"/> 里的消息写进 <c>SYS_JOB_LOG</c>。
/// </summary>
/// <remarks>
/// <para>
/// 队列里的载荷是 <see cref="OutboxMessage"/> 信封，<c>Payload</c> 才是 <see cref="JobLogMessage"/> 的 JSON。
/// 消费幂等靠收件箱（<c>SYS_MQ_INBOX</c>，唯一索引 <c>(tenantid, consumer, messageid)</c>），
/// 重复投递直接跳过——任务日志允许重试，但不能写成两条。
/// </para>
/// <para>
/// 重试耗尽（<see cref="MaxRetry"/> 次）后由 <see cref="FallbackAsync"/> 显式转投
/// <see cref="JobLogQueueNames.DeadLetter"/>：进死信的前提就是库写不进去，所以死信消费者只落文件，
/// 由人工决定补数还是丢弃。
/// </para>
/// </remarks>
[Consumer(JobLogQueueNames.Log, Qos = 4, RetryFaildRequeue = true)]
public sealed class MqJobLogConsumer(
    MqInboxGuard guard,
    IMessagePublisher publisher,
    ILogger<MqJobLogConsumer> logger) : IConsumer<OutboxMessage>
{
    /// <summary>业务重试上限（超过后进死信）。</summary>
    public const int MaxRetry = 5;

    private static readonly Action<BasicProperties> NoProperties = _ => { };

    /// <inheritdoc />
    public async Task ExecuteAsync(MessageHeader message, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;

        if (!await guard.TryBeginAsync(JobLogQueueNames.Log, messageId, body?.TenantId))
        {
            logger.LogDebug("[JobLogQueue] 重复的任务日志消息已跳过：{MessageId}", messageId);
            return;
        }

        JobLogMessage? payload;
        try
        {
            payload = JsonSerializer.Deserialize<JobLogMessage>(body?.Payload ?? string.Empty);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "[JobLogQueue] 任务日志载荷无法解析（messageId={MessageId}）", messageId);
            LogSaveHelper.LogSaveError(ex, $"[降级] 任务日志载荷无法解析（messageId={messageId}）：{body?.Payload}");
            await guard.CompleteAsync(JobLogQueueNames.Log, messageId, body?.TenantId);
            return;
        }

        var log = payload?.Log;
        if (log is null)
        {
            logger.LogWarning("[JobLogQueue] 任务日志消息缺少日志行，已丢弃（messageId={MessageId}）", messageId);
            await guard.CompleteAsync(JobLogQueueNames.Log, messageId, body?.TenantId);
            return;
        }

        // 调度侧回传时已经填好 Id / TenantId / CreatedId，这里只负责写库；
        // 用独立连接（不走请求作用域的租户/软删过滤器），避免平台身份与租户过滤影响落库。
        using var db = ConnInit.GetDbNew();
        await db.Insertable(log).ExecuteCommandAsync();

        await guard.CompleteAsync(JobLogQueueNames.Log, messageId, body?.TenantId);
    }

    /// <inheritdoc />
    public async Task FaildAsync(MessageHeader message, Exception ex, int retryCount, OutboxMessage body)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;
        logger.LogWarning(ex, "[JobLogQueue] 任务日志落库失败（第 {Retry} 次，messageId={MessageId}）", retryCount, messageId);

        await guard.FailAsync(
            JobLogQueueNames.Log,
            messageId,
            body?.TenantId,
            ex.Message,
            final: retryCount >= MaxRetry);
    }

    /// <inheritdoc />
    public Task<ConsumerState> FallbackAsync(MessageHeader message, OutboxMessage? body, Exception? ex)
    {
        var messageId = string.IsNullOrWhiteSpace(body?.MessageId) ? message.Id : body!.MessageId;
        logger.LogError(ex, "[JobLogQueue] 任务日志重试耗尽，转入死信队列 {Queue}（messageId={MessageId}）", JobLogQueueNames.DeadLetter, messageId);

        try
        {
            var deadLetter = new JobLogDeadLetterMessage
            {
                SourceQueue = JobLogQueueNames.Log,
                MessageId = messageId,
                TenantId = body?.TenantId,
                Payload = body?.Payload,
                Error = Truncate(ex?.Message, 500),
                DeadLetteredTime = DateTime.Now
            };

            publisher
                // 与 MqLogConsumer 同理：默认交换机保持空，路由键（=死信队列名）过名字空间。
                .PublishAsync(MqNaming.Exchange(JobLogQueueNames.DeadLetterExchange), MqNaming.RoutingKey(JobLogQueueNames.DeadLetterRoutingKey), deadLetter, NoProperties, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception publishEx)
        {
            logger.LogError(publishEx, "[JobLogQueue] 任务日志转投死信失败（messageId={MessageId}），降级落文件", messageId);
            LogSaveHelper.LogSaveError(publishEx, $"[降级] 任务日志转投死信失败（messageId={messageId}）：{body?.Payload}");
        }

        // 不再 NACK 重投：同一条毒消息会反复占住队列。
        return Task.FromResult(ConsumerState.Ack);
    }

    private static string? Truncate(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
