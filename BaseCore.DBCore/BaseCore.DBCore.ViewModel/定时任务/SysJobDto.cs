using BaseCore.DBCore.Model;
using BaseCore.DBCore.Model.Base;
using System;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 定时任务-保存Dto
    /// </summary>
    public class SysJobSaveDto : BaseCode
    {
        /// <summary>归属核心（应用/执行器标识）</summary>
        public string? Core { get; set; }

        /// <summary>任务分组</summary>
        public string? JobGroup { get; set; }

        /// <summary>Cron 表达式（Quartz 语法）</summary>
        public string Cron { get; set; } = string.Empty;

        /// <summary>服务地址（完整 http(s):// 前缀，空 = 用调度服务的 ApiBaseUrl；调外部接口时必填）</summary>
        public string? BaseUrl { get; set; }

        /// <summary>请求地址（相对路径拼服务地址；也可直接写完整地址）</summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>请求方式 GET/POST/PUT/DELETE</summary>
        public string HttpMethod { get; set; } = "POST";

        /// <summary>请求参数（JSON 体或查询串）</summary>
        public string? Params { get; set; }

        /// <summary>附加请求头（JSON 对象）</summary>
        public string? Headers { get; set; }

        /// <summary>授权方式（见 SysJobAuthType：0 无 / 1 Bearer / 2 自定义请求头 / 3 Basic）</summary>
        public int AuthType { get; set; }

        /// <summary>
        /// 授权凭据（Bearer/自定义头填令牌，Basic 填「用户名:密码」）。
        /// 列表回显的是掩码；提交掩码或留空表示沿用库里已有的凭据。
        /// </summary>
        public string? AuthToken { get; set; }

        /// <summary>自定义授权头名称（AuthType=2 时生效，默认 X-Api-Token）</summary>
        public string? AuthHeaderName { get; set; }

        /// <summary>超时秒数</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>失败重试次数</summary>
        public int RetryCount { get; set; }

        /// <summary>
        /// 复制来源任务主键（只有「复制」新增时才有值）。
        /// 界面列表里的授权凭据只有掩码，新任务要沿用源任务的令牌就得由服务端按这个主键取明文。
        /// </summary>
        public decimal? CopyFromId { get; set; }

        /// <summary>备注</summary>
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 定时任务-输出Dto
    /// </summary>
    /// <remarks>
    /// 契约测试要求 *OutDto 继承同名实体，所以这里继承 <see cref="SysJob"/>，
    /// 只额外补一个界面用的结果文案，不再重复声明实体已有的列。
    /// </remarks>
    public class SysJobOutDto : SysJob
    {
        /// <summary>
        /// 归属租户显示名（平台页跨租户总览用；由 <c>TenantScopeLabels</c> 回填，不落库）。
        /// 租户侧不填，界面也不加这一列。
        /// </summary>
        public string? TenantName { get; set; }

        /// <summary>最后执行结果文案（由 LastStatus 推导，不落库）</summary>
        public string? LastStatusText { get; set; }

        /// <summary>授权方式文案（由 AuthType 推导，不落库）</summary>
        public string? AuthTypeText { get; set; }

        /// <summary>运行状态文案（由 RuntimeStatus 推导：正常 / 执行中）</summary>
        public string? RuntimeStatusText { get; set; }
    }

    /// <summary>
    /// 定时任务-查询参数
    /// </summary>
    public class SysJobSearchDto : BaseSearch
    {
        /// <summary>任务编码</summary>
        public string? Code { get; set; }

        /// <summary>任务名称</summary>
        public string? Name { get; set; }
    }

    /// <summary>
    /// 定时任务-启用/停用参数
    /// </summary>
    public class SysJobSetStatusRequest
    {
        /// <summary>任务主键</summary>
        public decimal Id { get; set; }

        /// <summary>是否启用</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>
    /// 定时任务-立即执行参数
    /// </summary>
    public class SysJobTriggerRequest
    {
        /// <summary>任务主键</summary>
        public decimal Id { get; set; }
    }

    /// <summary>
    /// 定时任务执行明细-输出Dto
    /// </summary>
    /// <remarks>契约要求 *OutDto 继承同名实体；明细行与 <see cref="SysJobLog"/> 的列一一对应，直接继承。</remarks>
    public class SysJobLogOutDto : SysJobLog
    {
        /// <summary>
        /// 归属租户显示名（平台侧跨租户查看执行明细用；由 <c>TenantScopeLabels</c> 回填，不落库）。
        /// 租户侧不填，界面也不加这一列。
        /// </summary>
        public string? TenantName { get; set; }
    }

    /// <summary>
    /// 定时任务执行明细-查询参数
    /// </summary>
    public class SysJobLogSearchDto : BaseSearch
    {
        /// <summary>只看某个任务的明细（0 = 全部）</summary>
        public decimal JobId { get; set; }

        /// <summary>任务编码（模糊，平台侧按编码捞跨租户明细用）</summary>
        public string? JobCode { get; set; }

        /// <summary>租户编码（平台侧筛某个租户的明细；租户端不用传）</summary>
        public string? TenantId { get; set; }
    }

    /// <summary>
    /// 调度服务回传的执行结果（POST /api/UiJobReport/Report，走「定时任务令牌」）
    /// </summary>
    public class SysJobRunReport
    {
        /// <summary>任务主键</summary>
        public decimal JobId { get; set; }

        /// <summary>任务编码（任务被删时用于日志辨认）</summary>
        public string? JobCode { get; set; }

        /// <summary>任务名称</summary>
        public string? JobName { get; set; }

        /// <summary>归属核心</summary>
        public string? Core { get; set; }

        /// <summary>实际请求地址</summary>
        public string? Url { get; set; }

        /// <summary>实际调用的完整地址（含 http(s)://主机:端口 与查询串），排查问题时看这个</summary>
        public string? FullUrl { get; set; }

        /// <summary>传入参数（GET 为查询串，POST 等为请求体原文）</summary>
        public string? RequestParams { get; set; }

        /// <summary>请求方式</summary>
        public string? HttpMethod { get; set; }

        /// <summary>触发来源 Cron / Manual / Retry</summary>
        public string? TriggerType { get; set; }

        /// <summary>开始时间</summary>
        public DateTime? StartTime { get; set; }

        /// <summary>结束时间</summary>
        public DateTime? EndTime { get; set; }

        /// <summary>耗时毫秒</summary>
        public long DurationMs { get; set; }

        /// <summary>HTTP 状态码（0 = 未发出去）</summary>
        public int StatusCode { get; set; }

        /// <summary>是否成功</summary>
        public bool IsSuccess { get; set; }

        /// <summary>结果摘要</summary>
        public string? Message { get; set; }

        /// <summary>调度侧算出的下次执行时间（可空）</summary>
        public DateTime? NextRunTime { get; set; }
    }
}
