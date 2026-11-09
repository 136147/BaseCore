using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 定时任务（租户层级）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只做「接口级调用」的定时配置：一次执行 = 用配置里的 Token 按 <see cref="HttpMethod"/> 请求
    /// <see cref="Url"/>，带上 <see cref="Params"/> / <see cref="Headers"/>，按 <see cref="Cron"/> 触发。
    /// 所以字段参考 xxl-job 的「调度信息 + 执行目标」两段，去掉了脚本/分片/路由策略这些本系统用不上的东西。
    /// </para>
    /// <para>
    /// 调度侧（BaseCore.JobHost，Quartz.NET）读取本表生成 Cron 触发器，执行结果回写
    /// <see cref="LastRunTime"/> / <see cref="LastStatus"/> / <see cref="LastMessage"/> / <see cref="RunCount"/>，
    /// 并在 <c>SYS_JOB_LOG</c> 里留一条明细。配置改动由调度侧的同步任务按签名比对后重建触发器，不需要重启服务。
    /// </para>
    /// <para>
    /// 租户隔离走 <see cref="BaseEntity.TenantId"/>（继承自 BaseCode/BaseModel）：调度侧按租户取令牌身份调用，
    /// 不同租户的任务互不可见。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_JOB", IsCreateTableFiledSort = true)]
    public class SysJob : BaseCode
    {
        /// <summary>
        /// 归属核心（应用/执行器标识），用于把任务分组到某个业务核心，例如 <c>BaseCore</c> / <c>Order</c>
        /// </summary>
        [SugarColumn(ColumnDescription = "归属核心", IsNullable = true, Length = 50)]
        public string? Core { get; set; }

        /// <summary>
        /// 任务分组（业务分组，例如 订单 / 结算 / 同步）
        /// </summary>
        [SugarColumn(ColumnDescription = "任务分组", IsNullable = true, Length = 50)]
        public string? JobGroup { get; set; }

        /// <summary>
        /// Cron 表达式（Quartz 语法，5/6/7 段均可，例如 <c>0 0/5 * * * ?</c>）
        /// </summary>
        [SugarColumn(ColumnDescription = "Cron表达式", IsNullable = false, Length = 100)]
        public string Cron { get; set; } = string.Empty;

        /// <summary>
        /// 服务地址（完整前缀，例如 <c>http://10.0.0.8:8080</c>；空 = 用调度服务的 <c>JobHost:ApiBaseUrl</c>）。
        /// </summary>
        /// <remarks>
        /// 定时任务不只调本平台接口，也要调外部系统的接口。外部接口把「IP:端口（+路径前缀）」写在这里，
        /// <see cref="Url"/> 只写相对路径即可；两者拼起来就是最终地址。
        /// <see cref="Url"/> 本身写成完整 http(s) 地址时以它为准，本字段被忽略。
        /// </remarks>
        [SugarColumn(ColumnDescription = "服务地址", IsNullable = true, Length = 300)]
        public string? BaseUrl { get; set; }

        /// <summary>
        /// 请求地址：可写相对路径（拼 <see cref="BaseUrl"/>，为空时拼调度服务的 <c>JobHost:ApiBaseUrl</c>）或完整 URL
        /// </summary>
        [SugarColumn(ColumnDescription = "请求地址", IsNullable = false, Length = 300)]
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// 请求方式：GET / POST / PUT / DELETE（大小写不敏感，统一转大写）
        /// </summary>
        [SugarColumn(ColumnDescription = "请求方式", IsNullable = false, Length = 10)]
        public string HttpMethod { get; set; } = "POST";

        /// <summary>
        /// 请求参数：POST/PUT 当 JSON 体，GET/DELETE 当查询串（原样透传）
        /// </summary>
        [SugarColumn(ColumnDescription = "请求参数", ColumnDataType = "text", IsNullable = true)]
        public string? Params { get; set; }

        /// <summary>
        /// 附加请求头（JSON 对象，字符串值），例如 <c>{"X-Biz-Tenant":"T001"}</c>
        /// </summary>
        /// <remarks>
        /// 与 <see cref="AuthType"/> 生成的授权头合并：同一个头两边都配时以本字段为准（方便临时覆盖）。
        /// </remarks>
        [SugarColumn(ColumnDescription = "请求头", ColumnDataType = "text", IsNullable = true)]
        public string? Headers { get; set; }

        /// <summary>
        /// 授权方式（见 <see cref="SysJobAuthType"/>）：0 不带授权 / 1 Bearer / 2 自定义请求头 / 3 Basic
        /// </summary>
        /// <remarks>
        /// 定时任务调的是本平台业务接口时，去「接口令牌」页给租户申请一个固定令牌（Scope 勾
        /// 「定时任务 · 全部业务接口」或具体接口），把明文粘到这里即可；接口不需要授权就保持 0。
        /// </remarks>
        [SugarColumn(ColumnDescription = "授权方式", IsNullable = false)]
        public int AuthType { get; set; }

        /// <summary>
        /// 授权凭据：Bearer / 自定义请求头填令牌原文；Basic 填 <c>用户名:密码</c>（明文存库，只回显掩码）
        /// </summary>
        [SugarColumn(ColumnDescription = "授权凭据", ColumnDataType = "text", IsNullable = true)]
        public string? AuthToken { get; set; }

        /// <summary>
        /// 自定义授权头名称（<see cref="AuthType"/> = 2 时生效），默认 <c>X-Api-Token</c>
        /// </summary>
        [SugarColumn(ColumnDescription = "授权头名称", IsNullable = true, Length = 50)]
        public string? AuthHeaderName { get; set; }

        /// <summary>
        /// 单次请求超时秒数（1 - 600）
        /// </summary>
        [SugarColumn(ColumnDescription = "超时秒数", IsNullable = false)]
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>
        /// 失败重试次数（0 = 不重试）
        /// </summary>
        [SugarColumn(ColumnDescription = "失败重试次数", IsNullable = false)]
        public int RetryCount { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }

        /// <summary>
        /// 最后执行时间（调度侧回写）
        /// </summary>
        [SugarColumn(ColumnDescription = "最后执行时间", IsNullable = true)]
        public DateTime? LastRunTime { get; set; }

        /// <summary>
        /// 下次执行时间（调度侧回写，界面用来判断任务是否在正常调度）
        /// </summary>
        [SugarColumn(ColumnDescription = "下次执行时间", IsNullable = true)]
        public DateTime? NextRunTime { get; set; }

        /// <summary>
        /// 最后执行结果：0 未运行 / 1 成功 / 2 失败（见 <see cref="SysJobStatus"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "最后执行结果", IsNullable = false)]
        public int LastStatus { get; set; }

        /// <summary>
        /// 最后执行信息（成功写状态码与耗时，失败写异常摘要，截断 500 字符）
        /// </summary>
        [SugarColumn(ColumnDescription = "最后执行信息", IsNullable = true, Length = 500)]
        public string? LastMessage { get; set; }

        /// <summary>
        /// 累计执行次数（含失败）
        /// </summary>
        [SugarColumn(ColumnDescription = "累计执行次数", IsNullable = false)]
        public int RunCount { get; set; }

        /// <summary>
        /// 运行状态：0 正常（空闲）/ 1 执行中（见 <see cref="SysJobRuntimeStatus"/>）
        /// </summary>
        /// <remarks>
        /// 调度侧在真正发起请求前置 1，请求返回（成功或失败）后置 0；调度服务重启时会把残留的 1 复位成 0，
        /// 所以它只在「正在跑」时有意义，不能当作可靠的分布式锁。
        /// </remarks>
        [SugarColumn(ColumnDescription = "运行状态", IsNullable = false)]
        public int RuntimeStatus { get; set; }

        /// <summary>
        /// 本次执行开始时间（<see cref="RuntimeStatus"/> = 1 时写入，用来判断是否卡住）
        /// </summary>
        [SugarColumn(ColumnDescription = "执行开始时间", IsNullable = true)]
        public DateTime? RunningSince { get; set; }

        /// <summary>
        /// 手动触发请求时间：后台点「立即执行」时写入，调度服务看到非空就立刻执行一次并把它清空
        /// </summary>
        /// <remarks>
        /// 用「库里的一个时间戳」而不是 HTTP 直连调度服务，是为了让 BaseCore 与 JobHost
        /// 分开部署（甚至不同机器）时也能互通，且不需要两边都开着的时候才生效。
        /// </remarks>
        [SugarColumn(ColumnDescription = "手动触发时间", IsNullable = true)]
        public DateTime? RunNowTime { get; set; }
    }

    /// <summary>
    /// 定时任务的运行状态取值（与 <see cref="SysJob.RuntimeStatus"/> 对应）
    /// </summary>
    public static class SysJobRuntimeStatus
    {
        /// <summary>空闲（正常）</summary>
        public const int Normal = 0;

        /// <summary>正在执行</summary>
        public const int Running = 1;

        /// <summary>把运行状态转成界面文案</summary>
        public static string Describe(int status) => status == Running ? "执行中" : "正常";
    }

    /// <summary>
    /// 定时任务的最后执行结果取值（与 <see cref="SysJob.LastStatus"/> 对应）
    /// </summary>
    public static class SysJobStatus
    {
        /// <summary>还没跑过</summary>
        public const int Never = 0;

        /// <summary>最近一次成功</summary>
        public const int Success = 1;

        /// <summary>最近一次失败</summary>
        public const int Failed = 2;
    }

    /// <summary>
    /// 定时任务的授权方式（与 <see cref="SysJob.AuthType"/> 对应）
    /// </summary>
    /// <remarks>
    /// 目标接口不需要授权就选「无」；需要授权时，用租户「接口令牌」页签发的固定令牌，
    /// 按目标接口的取法选 Bearer（Authorization: Bearer xxx）、自定义请求头（默认 X-Api-Token）或 Basic。
    /// </remarks>
    public static class SysJobAuthType
    {
        /// <summary>不带授权</summary>
        public const int None = 0;

        /// <summary>Authorization: Bearer {token}</summary>
        public const int Bearer = 1;

        /// <summary>自定义请求头，头名见 <see cref="SysJob.AuthHeaderName"/>，值为令牌原文</summary>
        public const int ApiHeader = 2;

        /// <summary>HTTP Basic，凭据填「用户名:密码」</summary>
        public const int Basic = 3;

        /// <summary>界面下拉用的候选（值 / 文案）</summary>
        public static readonly (int Value, string Text)[] All =
        [
            (None, "无"),
            (Bearer, "Bearer 令牌"),
            (ApiHeader, "自定义请求头"),
            (Basic, "Basic 认证"),
        ];

        /// <summary>把授权方式转成界面文案</summary>
        public static string Describe(int authType) =>
            All.FirstOrDefault(x => x.Value == authType).Text ?? "无";
    }
}
