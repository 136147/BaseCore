using SqlSugar;

namespace BaseCore.JobHost.Data;

/// <summary>
/// SYS_JOB 任务定义（本工程自带的轻量 POCO，与 BaseCore.DBCore.Model 的 <c>SysJob</c> 列一一对应）。
/// </summary>
/// <remarks>
/// 刻意不引用 BaseCore.DBCore：JobHost 要能独立部署运行，只共享同一个数据库，不共享程序集。
/// 全局软删除过滤器在这里不生效，所有查询都必须显式写 <c>!x.IsDeleted</c>。
/// </remarks>
[SugarTable("SYS_JOB")]
public sealed class SysJob
{
    /// <summary>主键（雪花 Id，无自增，插入时必须自己赋值）。</summary>
    [SugarColumn(IsPrimaryKey = true)]
    public decimal Id { get; set; }

    /// <summary>任务编码（租户内唯一，≤20 字符）。</summary>
    public string? Code { get; set; }

    /// <summary>任务名称（≤20 字符，空则用编码）。</summary>
    public string? Name { get; set; }

    /// <summary>核心标识（业务分组用，可为空）。</summary>
    public string? Core { get; set; }

    /// <summary>任务分组。</summary>
    public string? JobGroup { get; set; }

    /// <summary>Cron 表达式（Quartz 六/七段格式）。</summary>
    public string Cron { get; set; } = string.Empty;

    /// <summary>服务地址（完整 http(s):// 前缀；空 = 用 JobHost:ApiBaseUrl）。</summary>
    public string? BaseUrl { get; set; }

    /// <summary>请求地址：绝对地址，或以 <c>/</c> 开头（按 BaseUrl / JobHost:ApiBaseUrl 补全）。</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>HTTP 方法：GET/POST/PUT/DELETE。</summary>
    public string HttpMethod { get; set; } = "POST";

    /// <summary>请求参数：GET 拼查询串，其余作为 JSON 请求体。</summary>
    public string? Params { get; set; }

    /// <summary>附加请求头（JSON 对象文本）。</summary>
    public string? Headers { get; set; }

    /// <summary>授权方式：0 无 / 1 Bearer / 2 自定义请求头 / 3 Basic。</summary>
    public int AuthType { get; set; }

    /// <summary>授权令牌（AuthType=3 时是 <c>用户名:密码</c>）。</summary>
    public string? AuthToken { get; set; }

    /// <summary>AuthType=2 时的请求头名（默认 X-Api-Token）。</summary>
    public string? AuthHeaderName { get; set; }

    /// <summary>超时秒数（1-600）。</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>失败重试次数（0-10）。</summary>
    public int RetryCount { get; set; }

    /// <summary>备注。</summary>
    public string? Remark { get; set; }

    /// <summary>最近执行时间。</summary>
    public DateTime? LastRunTime { get; set; }

    /// <summary>下次执行时间（由调度器回写）。</summary>
    public DateTime? NextRunTime { get; set; }

    /// <summary>最近结果：0 从未执行 / 1 成功 / 2 失败。</summary>
    public int LastStatus { get; set; }

    /// <summary>最近结果说明。</summary>
    public string? LastMessage { get; set; }

    /// <summary>累计执行次数。</summary>
    public int RunCount { get; set; }

    /// <summary>运行状态：0 正常 / 1 执行中（调度侧写）。</summary>
    public int RuntimeStatus { get; set; }

    /// <summary>本次执行开始时间（配合 <see cref="RuntimeStatus"/> 判断是否卡住）。</summary>
    public DateTime? RunningSince { get; set; }

    /// <summary>手动触发时间：后台点「立即执行」写这里，调度侧认领后置空。</summary>
    public DateTime? RunNowTime { get; set; }

    /// <summary>组织 Id。</summary>
    public decimal OrgId { get; set; }

    /// <summary>租户编码（字符串，不是 Id）。</summary>
    public string? TenantId { get; set; }

    /// <summary>是否启用。</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>是否已删除（软删）。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>创建人。</summary>
    public decimal? CreatedId { get; set; }

    /// <summary>更新人。</summary>
    public decimal? UpdatedId { get; set; }

    /// <summary>创建时间。</summary>
    public DateTime? CreatedTime { get; set; }

    /// <summary>更新时间。</summary>
    public DateTime? UpdatedTime { get; set; }
}

/// <summary>
/// SYS_JOB_LOG 任务执行明细（本工程自带的轻量 POCO）。
/// </summary>
[SugarTable("SYS_JOB_LOG")]
public sealed class SysJobLog
{
    /// <summary>主键（雪花 Id）。</summary>
    [SugarColumn(IsPrimaryKey = true)]
    public decimal Id { get; set; }

    /// <summary>所属任务 Id。</summary>
    public decimal JobId { get; set; }

    /// <summary>任务编码快照。</summary>
    public string? JobCode { get; set; }

    /// <summary>任务名称快照。</summary>
    public string? JobName { get; set; }

    /// <summary>核心标识快照。</summary>
    public string? Core { get; set; }

    /// <summary>请求地址快照。</summary>
    public string? Url { get; set; }

    /// <summary>实际调用的完整地址（含 http(s)://主机:端口 与查询串）。</summary>
    public string? FullUrl { get; set; }

    /// <summary>实际发出去的参数：GET 是查询串，其余方法是请求体原文。</summary>
    public string? RequestParams { get; set; }

    /// <summary>HTTP 方法快照。</summary>
    public string? HttpMethod { get; set; }

    /// <summary>触发方式：Cron / Manual。</summary>
    public string? TriggerType { get; set; }

    /// <summary>开始时间。</summary>
    public DateTime? StartTime { get; set; }

    /// <summary>结束时间。</summary>
    public DateTime? EndTime { get; set; }

    /// <summary>耗时（毫秒）。</summary>
    public long DurationMs { get; set; }

    /// <summary>HTTP 状态码（0 表示未拿到响应）。</summary>
    public int StatusCode { get; set; }

    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; set; }

    /// <summary>结果说明（≤1000 字符）。</summary>
    public string? Message { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>组织 Id。</summary>
    public decimal OrgId { get; set; }

    /// <summary>是否启用（历史列，固定 true）。</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>是否已删除。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>创建人。</summary>
    public decimal? CreatedId { get; set; }

    /// <summary>更新人。</summary>
    public decimal? UpdatedId { get; set; }

    /// <summary>创建时间。</summary>
    public DateTime? CreatedTime { get; set; }

    /// <summary>更新时间。</summary>
    public DateTime? UpdatedTime { get; set; }
}

/// <summary>
/// 租户信息里本工程需要的列（只读，用于判断租户是否存在、租户是否被停用）。
/// </summary>
[SugarTable("SYS_TENANT")]
public sealed class SysTenantInfo
{
    /// <summary>主键。</summary>
    [SugarColumn(IsPrimaryKey = true)]
    public decimal Id { get; set; }

    /// <summary>租户编码（数据库里存的字符串）。</summary>
    public string? Code { get; set; }

    /// <summary>租户名称。</summary>
    public string? Name { get; set; }

    /// <summary>租户状态（0 待审核 / 1 启用 / 2 停用 等，见 BaseCore.DBCore 的 SysTenantEnum）。</summary>
    public int Status { get; set; }

    /// <summary>是否系统租户。</summary>
    public bool IsSystem { get; set; }

    /// <summary>是否已删除。</summary>
    public bool IsDeleted { get; set; }
}
