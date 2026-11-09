using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 定时任务执行明细（每次触发一行）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SysJob"/> 分开两表：SYS_JOB 是配置（界面网格两屏就够），
    /// 明细是流水（量级与 Cron 频率成正比），分开才能各自设保留期、各自加索引。
    /// 调度侧每次执行完 INSERT 一行并回写 SYS_JOB 的汇总字段；界面按任务 Id 看最近若干条。
    /// </remarks>
    [SugarTable("SYS_JOB_LOG", IsCreateTableFiledSort = true)]
    public class SysJobLog : BaseEntity
    {
        /// <summary>任务主键（SYS_JOB.Id）</summary>
        [SugarColumn(ColumnDescription = "任务ID", IsNullable = false)]
        public decimal JobId { get; set; }

        /// <summary>任务编码快照（任务被删后明细仍可读）</summary>
        [SugarColumn(ColumnDescription = "任务编码", IsNullable = true, Length = 50)]
        public string? JobCode { get; set; }

        /// <summary>任务名称快照</summary>
        [SugarColumn(ColumnDescription = "任务名称", IsNullable = true, Length = 50)]
        public string? JobName { get; set; }

        /// <summary>归属核心快照</summary>
        [SugarColumn(ColumnDescription = "归属核心", IsNullable = true, Length = 50)]
        public string? Core { get; set; }

        /// <summary>实际请求地址</summary>
        [SugarColumn(ColumnDescription = "请求地址", IsNullable = true, Length = 300)]
        public string? Url { get; set; }

        /// <summary>
        /// 实际调用的完整地址（含 http(s)://主机:端口、查询串）。排查问题只看 <see cref="Url"/> 不够：
        /// 相对地址要靠「服务地址 / JobHost:ApiBaseUrl」拼，字段一改就看不出真正打到了哪里。
        /// </summary>
        [SugarColumn(ColumnDescription = "完整请求地址", IsNullable = true, Length = 500)]
        public string? FullUrl { get; set; }

        /// <summary>传入参数（GET 是拼进地址的查询串，POST 等是请求体原文，text 列不限长度）</summary>
        [SugarColumn(ColumnDescription = "传入参数", ColumnDataType = "text", IsNullable = true)]
        public string? RequestParams { get; set; }

        /// <summary>请求方式</summary>
        [SugarColumn(ColumnDescription = "请求方式", IsNullable = true, Length = 10)]
        public string? HttpMethod { get; set; }

        /// <summary>触发来源：Cron（定时）/ Manual（界面立即执行）/ Retry（失败重试）</summary>
        [SugarColumn(ColumnDescription = "触发来源", IsNullable = true, Length = 20)]
        public string? TriggerType { get; set; }

        /// <summary>开始时间</summary>
        [SugarColumn(ColumnDescription = "开始时间", IsNullable = true)]
        public DateTime? StartTime { get; set; }

        /// <summary>结束时间</summary>
        [SugarColumn(ColumnDescription = "结束时间", IsNullable = true)]
        public DateTime? EndTime { get; set; }

        /// <summary>耗时（毫秒）</summary>
        [SugarColumn(ColumnDescription = "耗时毫秒", IsNullable = false)]
        public long DurationMs { get; set; }

        /// <summary>HTTP 状态码（0 = 请求没发出去/超时）</summary>
        [SugarColumn(ColumnDescription = "状态码", IsNullable = false)]
        public int StatusCode { get; set; }

        /// <summary>是否成功</summary>
        [SugarColumn(ColumnDescription = "是否成功", IsNullable = false)]
        public bool IsSuccess { get; set; }

        /// <summary>结果摘要（成功写响应片段，失败写异常，截断 1000 字符）</summary>
        [SugarColumn(ColumnDescription = "结果摘要", IsNullable = true, Length = 1000)]
        public string? Message { get; set; }
    }
}
