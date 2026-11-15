using Furion.FriendlyException;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// <c>Messaging:Enabled=false</c> 时的发件箱占位实现。
/// </summary>
/// <remarks>
/// <para>关掉 RabbitMQ 时没有任何派发者，往 <c>SYS_OUTBOX</c> 写行只会永久堆在「待派发」状态，
/// 所以在关闭状态下这里直接抛带业务提示的异常，让调用方（重试日志、手动发送等）看到
/// 「消息队列未启用」而不是一条悄悄失败的行。</para>
/// <para>存在的必要性：消息中心的 <see cref="IMessageLogService"/>、<see cref="MessageDispatchService"/>
/// 都强依赖 <see cref="IOutboxPublisher"/>；之前关掉 MQ 时这个接口根本不注册，宿主在
/// <c>Build()</c> 的容器校验阶段就会抛 <c>Unable to resolve service for type IOutboxPublisher</c> 直接起不来
/// （集成测试就是踩到这个）。</para>
/// </remarks>
public sealed class DisabledOutboxPublisher : IOutboxPublisher
{
    /// <inheritdoc />
    public Task<string> EnqueueAsync<TMessage>(string queue, TMessage message, string? exchange = null, string? routingKey = null, CancellationToken cancellationToken = default)
        where TMessage : class
        => throw Oops.Oh("消息队列未启用（Messaging:Enabled=false），无法投递消息到队列 {0}。请联系管理员在配置文件里打开消息模块。", queue);
}
