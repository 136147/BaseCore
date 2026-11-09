using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 本地消息表（Outbox）：业务写库与「要发消息」在同一个数据库事务里落一行，
    /// 由后台派发器（OutboxDispatcher）推送到 RabbitMQ，失败按指数退避重试。
    /// </summary>
    /// <remarks>
    /// <para>为什么需要它：直接在业务方法里 <c>await publisher.PublishAsync(...)</c> 有两个坑 ——
    /// 事务回滚了消息却已经发出去（下游看到不存在的事实），或者事务提交了但 MQ 抖动/重启导致消息永久丢失。
    /// Outbox 用「库里有行 = 一定会发」把两个动作收敛成一次本地事务。</para>
    /// <para>状态：0=待发送、1=发送中、2=已发送、3=发送失败（超过最大重试，需人工介入或调用重试接口）。</para>
    /// <para>多租户：<see cref="BaseEntity.TenantId"/> 记录消息归属租户，派发器按全部租户扫描（后台任务没有租户上下文）。</para>
    /// </remarks>
    [SugarTable("SYS_OUTBOX", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_MessageId", nameof(SysOutbox.MessageId), OrderByType.Asc, true)]
    [SugarIndex("index_{table}_Status_NextRetry", nameof(SysOutbox.Status), OrderByType.Asc, nameof(SysOutbox.NextRetryTime), OrderByType.Asc, false)]
    public class SysOutbox : BaseEntity
    {
        /// <summary>
        /// 消息唯一标识（派发时写进消息体的 MessageId，消费端用它做幂等）
        /// </summary>
        [SugarColumn(ColumnDescription = "消息ID", Length = 64, IsNullable = false)]
        public string MessageId { get; set; } = string.Empty;

        /// <summary>
        /// 队列名（Maomi.MQ 的 routingKey；默认交换器为空字符串时等于队列名）
        /// </summary>
        [SugarColumn(ColumnDescription = "队列", Length = 200, IsNullable = false)]
        public string Queue { get; set; } = string.Empty;

        /// <summary>
        /// 交换器（空字符串 = RabbitMQ 默认交换器，直接按队列名投递）
        /// </summary>
        [SugarColumn(ColumnDescription = "交换器", Length = 200, IsNullable = true)]
        public string? Exchange { get; set; }

        /// <summary>
        /// 路由键（为空时取 <see cref="Queue"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "路由键", Length = 200, IsNullable = true)]
        public string? RoutingKey { get; set; }

        /// <summary>
        /// 消息体的 .NET 类型全名（消费端据此反序列化成具体事件类型）
        /// </summary>
        [SugarColumn(ColumnDescription = "消息类型", Length = 300, IsNullable = true)]
        public string? MessageType { get; set; }

        /// <summary>
        /// 消息体（JSON）
        /// </summary>
        [SugarColumn(ColumnDescription = "消息体", ColumnDataType = "text", IsNullable = false)]
        public string Payload { get; set; } = string.Empty;

        /// <summary>
        /// 状态：0=待发送、1=发送中、2=已发送、3=失败
        /// </summary>
        [SugarColumn(ColumnDescription = "状态", IsNullable = false)]
        public int Status { get; set; }

        /// <summary>
        /// 已重试次数
        /// </summary>
        [SugarColumn(ColumnDescription = "重试次数", IsNullable = false)]
        public int RetryCount { get; set; }

        /// <summary>
        /// 下次可发送时间（退避用；到点前派发器不会取这条）
        /// </summary>
        [SugarColumn(ColumnDescription = "下次重试时间", IsNullable = false)]
        public DateTime NextRetryTime { get; set; }

        /// <summary>
        /// 发送成功时间
        /// </summary>
        [SugarColumn(ColumnDescription = "发送时间", IsNullable = true)]
        public DateTime? PublishedTime { get; set; }

        /// <summary>
        /// 最近一次错误（截断到 500 字符）
        /// </summary>
        [SugarColumn(ColumnDescription = "最近错误", Length = 500, IsNullable = true)]
        public string? LastError { get; set; }

        /// <summary>
        /// 链路 ID（发布方写入，便于和日志/接口 traceId 对齐）
        /// </summary>
        [SugarColumn(ColumnDescription = "链路ID", Length = 100, IsNullable = true)]
        public string? TraceId { get; set; }
    }
}
