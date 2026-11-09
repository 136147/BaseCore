using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 发件箱消息信封：派发器把 <c>SYS_OUTBOX</c> 的一行包装成这个对象投递到 RabbitMQ，
/// 消费端据此拿到消息 ID（幂等键）、原始类型名与业务载荷。
/// </summary>
/// <remarks>
/// 用「信封 + 原始 JSON 字符串」而不是「原样发业务对象」，好处是发件箱只管存储、不需要知道业务类型：
/// 业务 A 发的事件和业务 B 发的事件共用一张表、一个派发器；消费端按 <see cref="MessageType"/> 自己反序列化。
/// </remarks>
public sealed class OutboxMessage
{
    /// <summary>消息唯一标识（= <c>SYS_OUTBOX.MessageId</c>，消费幂等键）。</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary>业务消息的 .NET 类型全名（如 <c>BaseCore.Messaging.Domain.DemoEvent</c>）。</summary>
    public string MessageType { get; set; } = string.Empty;

    /// <summary>业务消息的 JSON（由发布方序列化）。</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>归属租户（消费端写 <c>SYS_MQ_INBOX</c> 时沿用，保证跨租户不互相挡）。</summary>
    public string? TenantId { get; set; }

    /// <summary>业务发生时间。</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>链路 ID（发布方的 Activity.Id，便于和日志对齐）。</summary>
    public string? TraceId { get; set; }

    /// <summary>把 <see cref="Payload"/> 反序列化成具体事件类型；类型名对不上时返回 null。</summary>
    public TEvent? DeserializeEvent<TEvent>() where TEvent : class
        => string.IsNullOrWhiteSpace(Payload)
            ? null
            : JsonSerializer.Deserialize<TEvent>(Payload);
}

/// <summary>
/// 演示用事件：联调时往发件箱写一条，派发后由 <see cref="MqDemoConsumer"/> 消费并记入 <c>SYS_MQ_INBOX</c>。
/// </summary>
public sealed class DemoEvent
{
    /// <summary>演示内容。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>演示数值（用于核对消息体是否原样到达）。</summary>
    public int Number { get; set; }

    /// <summary>发送时间。</summary>
    public DateTime SentAt { get; set; }
}
