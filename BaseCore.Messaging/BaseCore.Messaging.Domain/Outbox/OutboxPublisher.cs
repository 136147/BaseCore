using System.Diagnostics;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 事务性发件箱的写入侧：把「要发一条消息」变成「往 <c>SYS_OUTBOX</c> 插一行」。
/// </summary>
/// <remarks>
/// <para><b>必须在业务事务内调用</b>：它用的是当前请求作用域的 <see cref="ISqlSugarClient"/>，
/// 会和业务写库共用同一个连接与事务（Furion 的 <c>[UnitOfWork]</c> / SqlSugar 的 <c>Ado.UseTran</c> 都算）。
/// 业务回滚 → 发件箱行一起回滚；业务提交 → 行一定在库里，由派发器保证最终投递。</para>
/// <para>不要在事务外「顺手」调用后自己再发一条 MQ：那等于绕过发件箱，回到会丢消息的老路。</para>
/// </remarks>
public interface IOutboxPublisher
{
    /// <summary>
    /// 写入一条待发送消息（不直接连 RabbitMQ）。
    /// </summary>
    /// <param name="queue">目标队列名（也是默认路由键）。</param>
    /// <param name="message">业务消息对象（会被序列化成 JSON 存入 Payload）。</param>
    /// <param name="exchange">交换器；为空表示走 RabbitMQ 默认交换器（按队列名投递）。</param>
    /// <param name="routingKey">路由键；为空时用 <paramref name="queue"/>。</param>
    /// <returns>消息 ID（消费端幂等键）。</returns>
    Task<string> EnqueueAsync<TMessage>(string queue, TMessage message, string? exchange = null, string? routingKey = null, CancellationToken cancellationToken = default)
        where TMessage : class;
}

/// <inheritdoc />
public sealed class OutboxPublisher : IOutboxPublisher
{
    private readonly ISqlSugarClient _db;

    /// <summary>构造。</summary>
    public OutboxPublisher(ISqlSugarClient db) => _db = db;

    /// <inheritdoc />
    public async Task<string> EnqueueAsync<TMessage>(string queue, TMessage message, string? exchange = null, string? routingKey = null, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        if (string.IsNullOrWhiteSpace(queue))
        {
            throw new ArgumentException("发件箱消息必须指定队列名。", nameof(queue));
        }

        ArgumentNullException.ThrowIfNull(message);

        var now = DateTime.Now;
        var row = new SysOutbox
        {
            // BaseEntity.Id 是 decimal 主键、没有自增，必须自己取雪花 ID；
            // 漏写会以 0 入库，第二条消息就会撞 sys_outbox_pkey 唯一键（23505）。
            Id = YitIdHelper.NextId(),
            MessageId = YitIdHelper.NextId().ToString(),
            Queue = queue,
            Exchange = exchange,
            RoutingKey = routingKey,
            MessageType = typeof(TMessage).FullName,
            Payload = JsonSerializer.Serialize(message),
            Status = 0,
            RetryCount = 0,
            NextRetryTime = now,
            CreatedTime = now,
            TenantId = HttpContextHelper.TenantId,
            TraceId = Activity.Current?.Id
        };

        // 与业务写库同一事务：这里不显式开事务，交给上层 UnitOfWork / UseTran。
        await _db.Insertable(row).ExecuteCommandAsync(cancellationToken);
        return row.MessageId;
    }
}
