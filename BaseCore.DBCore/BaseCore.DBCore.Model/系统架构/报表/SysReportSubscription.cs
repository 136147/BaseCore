using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 报表订阅：按 Cron 定时执行报表，把结果快照存到文件服务，供后续推送/下载
    /// </summary>
    /// <remarks>
    /// <para>成员约定：<see cref="Recipients"/> 存接收人（当前预留，后续接消息中心邮件/企业微信通道），
    /// <see cref="Params"/> 存运行参数 JSON（与 <c>ReportRunRequest.Params</c> 同结构），
    /// <see cref="TenantIds"/> 仅平台跨租户订阅使用（逗号分隔的租户编码）。</para>
    /// <para>调度在宿主内由 <c>ReportSubscriptionWorker</c> 轮询驱动（不依赖 JobHost），
    /// 每轮执行后写 <c>SYS_REPORT_SUBSCRIPTION_LOG</c> 并推进 <see cref="NextRunTime"/>。</para>
    /// </remarks>
    [SugarTable("SYS_REPORT_SUBSCRIPTION", IsCreateTableFiledSort = true)]
    public class SysReportSubscription : BaseCode
    {
        /// <summary>
        /// 报表 Id
        /// </summary>
        [SugarColumn(ColumnDescription = "报表Id", IsNullable = false)]
        public decimal ReportId { get; set; }

        /// <summary>
        /// Cron 表达式（Quartz 格式，例如 <c>0 0 8 * * ?</c>）
        /// </summary>
        [SugarColumn(ColumnDescription = "Cron表达式", IsNullable = false, Length = 50)]
        public string Cron { get; set; } = string.Empty;

        /// <summary>
        /// 运行参数（JSON 对象：字符串键值，与报表参数名对应）
        /// </summary>
        [SugarColumn(ColumnDescription = "运行参数", ColumnDataType = "text", IsNullable = true)]
        public string? Params { get; set; }

        /// <summary>
        /// 跨租户范围（逗号分隔的租户编码；仅平台报表可用）
        /// </summary>
        [SugarColumn(ColumnDescription = "跨租户范围", ColumnDataType = "text", IsNullable = true)]
        public string? TenantIds { get; set; }

        /// <summary>
        /// 接收人（邮箱/企业微信账号等，分号或逗号分隔；推送通道接入后使用）
        /// </summary>
        [SugarColumn(ColumnDescription = "接收人", IsNullable = true, Length = 500)]
        public string? Recipients { get; set; }

        /// <summary>
        /// 快照标题（为空取报表名称）
        /// </summary>
        [SugarColumn(ColumnDescription = "快照标题", IsNullable = true, Length = 100)]
        public string? Subject { get; set; }

        /// <summary>
        /// 上次执行时间
        /// </summary>
        [SugarColumn(ColumnDescription = "上次执行时间", IsNullable = true)]
        public DateTime? LastRunTime { get; set; }

        /// <summary>
        /// 下次执行时间
        /// </summary>
        [SugarColumn(ColumnDescription = "下次执行时间", IsNullable = true)]
        public DateTime? NextRunTime { get; set; }

        /// <summary>
        /// 上次执行状态（0 成功 / 1 失败）
        /// </summary>
        [SugarColumn(ColumnDescription = "上次执行状态", IsNullable = false, DefaultValue = "0")]
        public int LastStatus { get; set; }

        /// <summary>
        /// 上次执行结果说明
        /// </summary>
        [SugarColumn(ColumnDescription = "上次执行说明", IsNullable = true, Length = 500)]
        public string? LastMessage { get; set; }

        /// <summary>
        /// 累计执行次数
        /// </summary>
        [SugarColumn(ColumnDescription = "累计执行次数", IsNullable = false, DefaultValue = "0")]
        public int RunCount { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 500)]
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 报表订阅执行日志（每次定时/手动执行一行，快照存文件服务）
    /// </summary>
    [SugarTable("SYS_REPORT_SUBSCRIPTION_LOG", IsCreateTableFiledSort = true)]
    public class SysReportSubscriptionLog : BaseEntity
    {
        /// <summary>
        /// 订阅 Id
        /// </summary>
        [SugarColumn(ColumnDescription = "订阅Id", IsNullable = false)]
        public decimal SubscriptionId { get; set; }

        /// <summary>
        /// 订阅编码（冗余，订阅删除后日志仍可读）
        /// </summary>
        [SugarColumn(ColumnDescription = "订阅编码", IsNullable = true, Length = 50)]
        public string? SubscriptionCode { get; set; }

        /// <summary>
        /// 报表 Id
        /// </summary>
        [SugarColumn(ColumnDescription = "报表Id", IsNullable = false)]
        public decimal ReportId { get; set; }

        /// <summary>
        /// 报表名称（冗余）
        /// </summary>
        [SugarColumn(ColumnDescription = "报表名称", IsNullable = true, Length = 100)]
        public string? ReportName { get; set; }

        /// <summary>
        /// 执行时间
        /// </summary>
        [SugarColumn(ColumnDescription = "执行时间", IsNullable = false)]
        public DateTime RunTime { get; set; }

        /// <summary>
        /// 触发方式（0 定时 / 1 手动）
        /// </summary>
        [SugarColumn(ColumnDescription = "触发方式", IsNullable = false, DefaultValue = "0")]
        public int TriggerType { get; set; }

        /// <summary>
        /// 是否成功
        /// </summary>
        [SugarColumn(ColumnDescription = "是否成功", IsNullable = false)]
        public bool Ok { get; set; }

        /// <summary>
        /// 结果说明（失败原因或生成文件名）
        /// </summary>
        [SugarColumn(ColumnDescription = "结果说明", IsNullable = true, Length = 500)]
        public string? Message { get; set; }

        /// <summary>
        /// 数据行数
        /// </summary>
        [SugarColumn(ColumnDescription = "数据行数", IsNullable = false, DefaultValue = "0")]
        public int RowCount { get; set; }

        /// <summary>
        /// 耗时（毫秒）
        /// </summary>
        [SugarColumn(ColumnDescription = "耗时毫秒", IsNullable = false, DefaultValue = "0")]
        public long DurationMs { get; set; }

        /// <summary>
        /// 快照文件对象键（文件服务，为空表示未生成）
        /// </summary>
        [SugarColumn(ColumnDescription = "快照文件Key", IsNullable = true, Length = 512)]
        public string? FileKey { get; set; }

        /// <summary>
        /// 快照文件名
        /// </summary>
        [SugarColumn(ColumnDescription = "快照文件名", IsNullable = true, Length = 256)]
        public string? FileName { get; set; }
    }
}
