using BaseCore.DBCore.Model;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 日志消息的队列名常量（队列名一旦上线就是「契约」，改名字等于换队列，历史消息会残留在旧队列里）。
/// </summary>
/// <remarks>
/// <para>
/// 命名统一用 <c>basecore.</c> 前缀 + 业务域，和演示队列 <c>basecore.demo</c> 同一套规则，
/// 避免与其它系统/其它版本的消费者抢同一个队列名（同名队列的 Qos、重试参数不一致会直接让消费端启动失败）。
/// </para>
/// <para>三个名字的含义：</para>
/// <list type="bullet">
/// <item><see cref="Log"/>：通用日志队列。操作日志与接口访问日志都走这一条，靠消息里的 <see cref="LogMessage.Kind"/> 分流，
/// 好处是「日志」只有一个消费位点，扩容时按消费者数量水平分担即可；</item>
/// <item><see cref="DeadLetter"/>：死信队列。消费端重试耗尽（默认 5 次）后由应用显式转投到这里，
/// 再由 <see cref="MqLogDeadLetterConsumer"/> 落到文件日志，便于人工补数；</item>
/// <item><see cref="DeadLetterExchange"/>：死信走<b>默认交换机</b>（空字符串）+ routingKey=队列名。
/// 刻意不使用 broker 端的 <c>x-dead-letter-exchange</c>：队列参数在首次声明时就固定了，
/// 事后给一个已存在的队列补 DLX 参数会报 <c>PRECONDITION_FAILED</c> 且导致消费端起不来；
/// 应用级转投则对队列参数零要求，也不会和别的系统共用队列时打架。</item>
/// </list>
/// </remarks>
public static class LogQueueNames
{
    /// <summary>通用日志队列名。</summary>
    public const string Log = "basecore.log";

    /// <summary>死信队列名。</summary>
    public const string DeadLetter = "basecore.log.dlq";

    /// <summary>死信投递用的交换机名：默认交换机（按 routingKey 直接路由到同名队列）。</summary>
    public const string DeadLetterExchange = "";

    /// <summary>死信投递的 routingKey（= 死信队列名）。</summary>
    public const string DeadLetterRoutingKey = DeadLetter;
}

/// <summary>
/// 日志消息类型（<see cref="LogMessage.Kind"/> 的取值）。
/// </summary>
public static class LogMessageKinds
{
    /// <summary>操作日志（SYS_OPERATION_LOG）。</summary>
    public const string Operation = "op";

    /// <summary>接口访问日志（API_ACCESS_LOG）。</summary>
    public const string Access = "api";
}

/// <summary>
/// 通用日志消息：一个信封同时承载两种日志，消费者按 <see cref="Kind"/> 决定写哪张表。
/// </summary>
/// <remarks>
/// <para>
/// 直接把实体放进消息体（而不是再定义一套 DTO）：日志字段会随业务演进（比如以后加「浏览器 UA」），
/// 两套模型必然漂移；消息体只用于「搬运一条已经组装好的行」，用实体最省事，消费端拿到就能 INSERT。
/// </para>
/// <para>
/// 注意 <see cref="SysOperationLog.Id"/> 已经在生产端生成（雪花 ID）——消费端直接插入，不做二次分配，
/// 这样生产端才能立刻把日志 ID 通过响应头 <c>X-Op-Log-Id</c> 告诉调用方（异步落库也不影响这条链路）。
/// </para>
/// </remarks>
public sealed class LogMessage
{
    /// <summary>日志类型，取 <see cref="LogMessageKinds"/> 里的常量。</summary>
    public string Kind { get; set; } = LogMessageKinds.Operation;

    /// <summary>操作日志（<see cref="Kind"/> = op 时必填）。</summary>
    public SysOperationLog? Operation { get; set; }

    /// <summary>接口访问日志（<see cref="Kind"/> = api 时必填）。</summary>
    public ApiAccessLog? Access { get; set; }

    /// <summary>入队时间（排查「消息为什么晚到」时用，不落库）。</summary>
    public DateTime EnqueuedTime { get; set; } = DateTime.Now;

    /// <summary>链路追踪 ID（取当前 Activity，便于和业务日志对齐）。</summary>
    public string? TraceId { get; set; }
}

/// <summary>
/// 死信消息：日志落库重试耗尽后转投到 <see cref="LogQueueNames.DeadLetter"/> 的载荷。
/// </summary>
/// <remarks>
/// 它承载的是「原始消息 + 失败原因」的完整快照，且<b>不含实体</b>——死信通常是库不可用/表结构不对，
/// 再来一次 INSERT 也大概率失败，所以死信消费者只负责落文件，由人工决定补数还是丢弃。
/// </remarks>
public sealed class LogDeadLetterMessage
{
    /// <summary>来源队列名。</summary>
    public string SourceQueue { get; set; } = LogQueueNames.Log;

    /// <summary>原始消息 ID。</summary>
    public string? MessageId { get; set; }

    /// <summary>原始消息类型（OutboxMessage 的 MessageType 字段）。</summary>
    public string? MessageType { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>原始消息载荷（<see cref="LogMessage"/> 的 JSON）。</summary>
    public string? Payload { get; set; }

    /// <summary>最后一次失败原因。</summary>
    public string? Error { get; set; }

    /// <summary>转投死信的时间。</summary>
    public DateTime DeadLetteredTime { get; set; } = DateTime.Now;
}
