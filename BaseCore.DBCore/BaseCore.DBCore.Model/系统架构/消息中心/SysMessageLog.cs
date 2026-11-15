using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息发送日志：一条消息对一个收件人、一个渠道就是一行，状态流转
    /// 待发送(0) → 发送中(1) → 已发送(2)；失败置异常(3)，重试耗尽进死信(4)。
    /// </summary>
    /// <remarks>
    /// 日志页在「日志管理」下（与操作日志、接口日志同组），平台/租户都能查；
    /// 死信行会被投到本渠道自己的死信队列 <c>basecore.message.&lt;渠道&gt;.dlq</c>（人工转入死信也走同一条），
    /// 同时记本地文件日志并给租户管理员发邮件。
    /// </remarks>
    [SugarTable("SYS_MESSAGE_LOG", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Status", nameof(SysMessageLog.Status), OrderByType.Asc, false)]
    [SugarIndex("index_{table}_MessageId", nameof(SysMessageLog.MessageId), OrderByType.Asc, false)]
    public class SysMessageLog : BaseEntity
    {
        /// <summary>站内消息 ID（仅站内渠道有值；外部渠道为 0）</summary>
        [SugarColumn(ColumnDescription = "消息ID", IsNullable = false)]
        public decimal MessageId { get; set; }

        /// <summary>模板 ID</summary>
        [SugarColumn(ColumnDescription = "模板ID", IsNullable = false)]
        public decimal TemplateId { get; set; }

        /// <summary>发送人用户 ID（0/null = 系统自动发送）</summary>
        [SugarColumn(ColumnDescription = "发送人ID", IsNullable = true)]
        public decimal? SenderId { get; set; }

        /// <summary>发送人昵称（为空表示系统发送）</summary>
        [SugarColumn(ColumnDescription = "发送人", Length = 50, IsNullable = true)]
        public string? SenderName { get; set; }

        /// <summary>发送渠道（<see cref="MessageChannelType"/>）</summary>
        [SugarColumn(ColumnDescription = "发送渠道", IsNullable = false)]
        public int Channel { get; set; }

        /// <summary>收件人用户 ID</summary>
        [SugarColumn(ColumnDescription = "收件人ID", IsNullable = false)]
        public decimal ReceiverId { get; set; }

        /// <summary>收件人昵称</summary>
        [SugarColumn(ColumnDescription = "收件人", Length = 50, IsNullable = true)]
        public string? ReceiverName { get; set; }

        /// <summary>接收地址（邮箱/手机号/企微用户 ID 等；站内为 internal）</summary>
        [SugarColumn(ColumnDescription = "接收地址", Length = 200, IsNullable = true)]
        public string? ReceiverAddress { get; set; }

        /// <summary>发送状态（<see cref="MessageLogStatus"/>）</summary>
        [SugarColumn(ColumnDescription = "发送状态", IsNullable = false)]
        public int Status { get; set; }

        /// <summary>已重试次数</summary>
        [SugarColumn(ColumnDescription = "重试次数", IsNullable = false)]
        public int RetryCount { get; set; }

        /// <summary>下次重试时间</summary>
        [SugarColumn(ColumnDescription = "下次重试时间", IsNullable = true)]
        public DateTime? NextRetryTime { get; set; }

        /// <summary>发送成功时间</summary>
        [SugarColumn(ColumnDescription = "发送时间", IsNullable = true)]
        public DateTime? SendTime { get; set; }

        /// <summary>最后一次失败原因</summary>
        [SugarColumn(ColumnDescription = "失败原因", Length = 500, IsNullable = true)]
        public string? LastError { get; set; }

        /// <summary>渠道侧回执 ID（便于到渠道后台对账）</summary>
        [SugarColumn(ColumnDescription = "渠道回执", Length = 200, IsNullable = true)]
        public string? ExternalId { get; set; }
    }
}
