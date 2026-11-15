using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 站内消息：每个收件人一行，右上角通知栏按未读/已读分开展示。
    /// </summary>
    /// <remarks>
    /// 「未读转已读」走 SignalR 推送（复用 <c>InternalSocket</c> 的 <c>ReceiveMessage</c>），
    /// 消息行本身落这张表；外部渠道（企微/飞书/…）只留发送日志，不落这张表。
    /// </remarks>
    [SugarTable("SYS_MESSAGE", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Receiver_Read", nameof(SysMessage.ReceiverId), OrderByType.Asc, false)]
    public class SysMessage : BaseEntity
    {
        /// <summary>收件人用户 ID</summary>
        [SugarColumn(ColumnDescription = "收件人ID", IsNullable = false)]
        public decimal ReceiverId { get; set; }

        /// <summary>收件人昵称（发送时的快照，便于日志里辨认）</summary>
        [SugarColumn(ColumnDescription = "收件人", Length = 50, IsNullable = true)]
        public string? ReceiverName { get; set; }

        /// <summary>标题（模板渲染后的成品）</summary>
        [SugarColumn(ColumnDescription = "标题", Length = 200, IsNullable = false)]
        public string Title { get; set; } = string.Empty;

        /// <summary>正文（模板渲染后的成品）</summary>
        [SugarColumn(ColumnDescription = "正文", ColumnDataType = "text", IsNullable = true)]
        public string? Content { get; set; }

        /// <summary>模板 ID（0 = 调用方直接给标题正文，没用模板）</summary>
        [SugarColumn(ColumnDescription = "模板ID", IsNullable = false)]
        public decimal TemplateId { get; set; }

        /// <summary>发送人用户 ID（0/null = 系统自动发送，如按钮动作触发的通知）</summary>
        [SugarColumn(ColumnDescription = "发送人ID", IsNullable = true)]
        public decimal? SenderId { get; set; }

        /// <summary>发送人昵称（发送时的快照；为空表示系统发送）</summary>
        [SugarColumn(ColumnDescription = "发送人", Length = 50, IsNullable = true)]
        public string? SenderName { get; set; }

        /// <summary>点击后跳转的后台路径</summary>
        [SugarColumn(ColumnDescription = "跳转路径", Length = 200, IsNullable = true)]
        public string? LinkPath { get; set; }

        /// <summary>点击后附带并回填到查询框的查询串</summary>
        [SugarColumn(ColumnDescription = "跳转查询", Length = 300, IsNullable = true)]
        public string? LinkQuery { get; set; }

        /// <summary>是否已读</summary>
        [SugarColumn(ColumnDescription = "是否已读", IsNullable = false)]
        public bool IsRead { get; set; }

        /// <summary>读取时间</summary>
        [SugarColumn(ColumnDescription = "读取时间", IsNullable = true)]
        public DateTime? ReadTime { get; set; }

        /// <summary>发送时间（站内信落库即发送成功）</summary>
        [SugarColumn(ColumnDescription = "发送时间", IsNullable = true)]
        public DateTime? SendTime { get; set; }

        /// <summary>来源（菜单编码/业务编码，便于按模块筛选）</summary>
        [SugarColumn(ColumnDescription = "来源", Length = 80, IsNullable = true)]
        public string? Source { get; set; }
    }
}
