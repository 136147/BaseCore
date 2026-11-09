using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消费端幂等屏障（Inbox）：消费者处理成功前先在这里登记 <see cref="MessageId"/>，
    /// 命中唯一索引即认为「已经处理过」，直接确认消息，避免 RabbitMQ 至少一次投递带来的重复执行业务。
    /// </summary>
    /// <remarks>
    /// <para>状态：0=处理中、1=已成功、2=已失败（重试耗尽）。处理中的行如果长时间不更新，
    /// 说明消费者进程中途退出，可按 <see cref="ReceivedTime"/> 清理后允许重投。</para>
    /// <para>唯一键 = 租户 + 消费者 + 消息 ID：同一个消息被多个不同消费者订阅时互不干扰，
    /// 不同租户即使消息 ID 撞车也不会互相挡。</para>
    /// </remarks>
    [SugarTable("SYS_MQ_INBOX", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Consumer_MessageId", nameof(SysMqInbox.TenantId), OrderByType.Asc, nameof(SysMqInbox.Consumer), OrderByType.Asc, nameof(SysMqInbox.MessageId), OrderByType.Asc, true)]
    public class SysMqInbox : BaseEntity
    {
        /// <summary>
        /// 消息唯一标识（与发布方 SYS_OUTBOX.MessageId 一致）
        /// </summary>
        [SugarColumn(ColumnDescription = "消息ID", Length = 64, IsNullable = false)]
        public string MessageId { get; set; } = string.Empty;

        /// <summary>
        /// 消费者标识（一般填队列名或消费者类型名）
        /// </summary>
        [SugarColumn(ColumnDescription = "消费者", Length = 200, IsNullable = false)]
        public string Consumer { get; set; } = string.Empty;

        /// <summary>
        /// 状态：0=处理中、1=已成功、2=已失败
        /// </summary>
        [SugarColumn(ColumnDescription = "状态", IsNullable = false)]
        public int Status { get; set; }

        /// <summary>
        /// 重试次数（由消费者在 <c>FaildAsync</c> 里累加）
        /// </summary>
        [SugarColumn(ColumnDescription = "重试次数", IsNullable = false)]
        public int RetryCount { get; set; }

        /// <summary>
        /// 收到消息的时间
        /// </summary>
        [SugarColumn(ColumnDescription = "接收时间", IsNullable = true)]
        public DateTime? ReceivedTime { get; set; }

        /// <summary>
        /// 处理完成（或放弃）的时间
        /// </summary>
        [SugarColumn(ColumnDescription = "完成时间", IsNullable = true)]
        public DateTime? CompletedTime { get; set; }

        /// <summary>
        /// 最近一次错误（截断到 500 字符）
        /// </summary>
        [SugarColumn(ColumnDescription = "最近错误", Length = 500, IsNullable = true)]
        public string? LastError { get; set; }
    }
}
