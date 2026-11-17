namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 报表订阅输出（列表多带报表名称，便于界面直接显示）
    /// </summary>
    public class SysReportSubscriptionOutDto : SysReportSubscription
    {
        /// <summary>
        /// 报表名称（由服务层回填）
        /// </summary>
        public string? ReportName { get; set; }
    }

    /// <summary>
    /// 报表订阅保存（只允许改报表、Cron、参数、接收人、启停）
    /// </summary>
    public class SysReportSubscriptionSaveDto : SysReportSubscription
    {
    }

    /// <summary>
    /// 报表订阅查询
    /// </summary>
    public class SysReportSubscriptionSearchDto : BaseSearch
    {
        /// <summary>
        /// 按报表过滤
        /// </summary>
        public decimal? ReportId { get; set; }
    }

    /// <summary>
    /// 报表订阅执行日志输出
    /// </summary>
    public class SysReportSubscriptionLogOutDto : SysReportSubscriptionLog
    {
    }

    /// <summary>
    /// 报表订阅执行日志查询
    /// </summary>
    public class SysReportSubscriptionLogSearchDto : BaseSearch
    {
        /// <summary>
        /// 按订阅过滤
        /// </summary>
        public decimal? SubscriptionId { get; set; }

        /// <summary>
        /// 只看失败的
        /// </summary>
        public bool? OnlyFailed { get; set; }
    }

    /// <summary>
    /// 报表订阅执行结果
    /// </summary>
    public class ReportSubscriptionRunResult
    {
        /// <summary>是否成功</summary>
        public bool Ok { get; set; }

        /// <summary>结果说明</summary>
        public string? Message { get; set; }

        /// <summary>生成文件名（成功时）</summary>
        public string? FileName { get; set; }

        /// <summary>数据行数</summary>
        public int RowCount { get; set; }

        /// <summary>耗时毫秒</summary>
        public long DurationMs { get; set; }
    }
}
