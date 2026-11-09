using BaseCore.DBCore.Model;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 定时任务执行日志（<c>SYS_JOB_LOG</c>）的队列名常量。
/// </summary>
/// <remarks>
/// <para>
/// 单独一条队列而不是复用 <see cref="LogQueueNames.Log"/>：任务日志的量与形态都和操作日志不同
/// （高频、按任务维度查询、需要和 <c>SYS_JOB</c> 的汇总字段对齐），单独一条队列可以独立限流/扩容，
/// 一个任务疯狂触发也压不垮操作日志的消费。
/// </para>
/// <para>
/// 命名沿用 <c>basecore.</c> 前缀：<see cref="Log"/> = <c>basecore.job.log</c>、<see cref="DeadLetter"/> = <c>basecore.job.log.dlq</c>。
/// 队列参数（Qos、durable）首次声明即固定，改名等于换队列，上线后不要再动。
/// </para>
/// </remarks>
public static class JobLogQueueNames
{
    /// <summary>任务执行日志队列。</summary>
    public const string Log = "basecore.job.log";

    /// <summary>任务执行日志死信队列。</summary>
    public const string DeadLetter = "basecore.job.log.dlq";

    /// <summary>死信投递交换机（默认交换机，按 routingKey 直投同名队列）。</summary>
    public const string DeadLetterExchange = "";

    /// <summary>死信投递 routingKey（= 死信队列名）。</summary>
    public const string DeadLetterRoutingKey = DeadLetter;
}

/// <summary>
/// 任务执行日志消息：信封里直接装一行已经组装好的 <see cref="SysJobLog"/>。
/// </summary>
/// <remarks>
/// 与 <see cref="LogMessage"/> 同样的取舍：不再定义一套 DTO，字段演进不会漂移；
/// <see cref="SysJobLog.Id"/> 在生产端（BaseCore 的回传接口）就已生成，消费端直接插入，不做二次分配。
/// </remarks>
public sealed class JobLogMessage
{
    /// <summary>任务执行日志行（必填）。</summary>
    public SysJobLog? Log { get; set; }

    /// <summary>入队时间（排查「消息为什么晚到」时用，不落库）。</summary>
    public DateTime EnqueuedTime { get; set; } = DateTime.Now;

    /// <summary>链路追踪 ID。</summary>
    public string? TraceId { get; set; }
}

/// <summary>
/// 任务日志死信：落库重试耗尽后转投到 <see cref="JobLogQueueNames.DeadLetter"/> 的载荷。
/// </summary>
public sealed class JobLogDeadLetterMessage
{
    /// <summary>来源队列名。</summary>
    public string SourceQueue { get; set; } = JobLogQueueNames.Log;

    /// <summary>原始消息 ID。</summary>
    public string? MessageId { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>原始载荷（<see cref="JobLogMessage"/> 的 JSON）。</summary>
    public string? Payload { get; set; }

    /// <summary>最后一次失败原因。</summary>
    public string? Error { get; set; }

    /// <summary>转投死信的时间。</summary>
    public DateTime DeadLetteredTime { get; set; } = DateTime.Now;
}
