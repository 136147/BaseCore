namespace BaseCore.JobHost;

/// <summary>
/// JobHost 配置（配置节 <c>JobHost</c>，独立运行时来自 <c>jobhost.appsettings.json</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 与旧版（HTTP 调 <c>/api/UiJobReport/Jobs</c> 拉任务）相比新增了直连数据库与独立 Web 前端所需的配置项，
/// 旧键（<see cref="AutoStart"/> / <see cref="ApiBaseUrl"/> / <see cref="Token"/> / <see cref="TenantId"/> /
/// <see cref="DefaultRetryCount"/>）继续保留，语义不变：
/// </para>
/// <list type="bullet">
/// <item><see cref="AutoStart"/>：BaseCore 进程内调用 <c>AddBaseCoreJobHost</c> 的开关（BaseCore/Program.cs 读它）；</item>
/// <item><see cref="ApiBaseUrl"/>：任务里以 <c>/</c> 开头的相对 URL 按它拼成绝对地址；</item>
/// <item><see cref="Token"/> / <see cref="TenantId"/>：旧版 HTTP 拉取任务用的调度令牌，直连数据库后不再使用（保留以兼容旧配置）。</item>
/// </list>
/// </remarks>
public sealed class JobHostOptions
{
    /// <summary>配置节名称。</summary>
    public const string SectionName = "JobHost";

    /// <summary>
    /// 是否启用。独立运行（本工程的 <c>Program</c>）时 <c>false</c> 表示不启动、打印提示后直接退出。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 供 BaseCore 进程内调用（<c>JobHost:AutoStart=true</c>）时启用调度器。此模式下不监听端口。
    /// </summary>
    public bool AutoStart { get; set; }

    /// <summary>
    /// 宿主是否拉起程序目录下 <c>Job\BaseCore.JobHost.exe</c> 子进程（单机部署一键启动）。
    /// </summary>
    /// <remarks>只被 BaseCore 进程读取；调度服务自己也读这一节，但它是通过命令行 <c>--JobHost:Enabled=true</c> 被拉起的。</remarks>
    public bool Launch { get; set; }

    /// <summary>发布时 JobHost 所在子目录（相对程序目录，默认 <c>Job</c>）。</summary>
    public string LaunchFolder { get; set; } = "Job";

    /// <summary>调度服务对外地址：后台菜单嵌入用（SYS_APP 里 jobhost 应用的地址）与票据来源校验都取它。</summary>
    public string PublicUrl { get; set; } = "http://127.0.0.1:5299";

    /// <summary>独立运行时的监听地址（分号分隔，例如 <c>http://127.0.0.1:5299</c>）。</summary>
    public string Urls { get; set; } = "http://127.0.0.1:5299";

    /// <summary>调度与页面直连的数据库连接串（与 BaseCore 的 DBConfig 指向同一个库）。</summary>
    public string ConnectionString { get; set; } = "Server=localhost;Database=BaseCoreDb;User Id=ywz;Password=1234;";

    /// <summary>数据库类型（映射到 <c>SqlSugar.DbType</c>），默认 PostgreSQL。</summary>
    public string DbType { get; set; } = "PostgreSQL";

    /// <summary>任务相对 URL 的基地址（旧语义：HTTP 拉任务时也是它）。</summary>
    public string ApiBaseUrl { get; set; } = "http://127.0.0.1:5199";

    /// <summary>登录页代理与「会话是否还有效」回问所用的 BaseCore 站点地址（<c>/api/auth/login</c>、<c>/api/Auth/Session</c> 所在站点）。</summary>
    public string BaseCoreBaseUrl { get; set; } = "http://127.0.0.1:5199";

    /// <summary>
    /// 发给浏览器的 BaseCore 站点地址（登录页跳转、退出登录用）。留空 = 按请求现算；只有「本服务拆成独立端口/独立域名对外、
    /// 请求里读不出主应用站点」时才写死，如 <c>http://ywz136147.top</c>。
    /// </summary>
    /// <remarks>与 <see cref="BaseCoreBaseUrl"/> 分工：那个是**进程内 HTTP 调用**用的（保持回环最快），这个是**浏览器跳转**用的。</remarks>
    public string? BrowserBaseUrl { get; set; }

    /// <summary>JWT 签名配置文件（相对程序目录，或绝对路径），默认 <c>jwt.json</c>。</summary>
    public string JwtFile { get; set; } = "jwt.json";

    /// <summary>任务同步间隔（秒）：每轮从 SYS_JOB 读取配置并按签名重建触发器。</summary>
    public int PollIntervalSeconds { get; set; } = 30;

    /// <summary>
    /// 「立即执行」请求的轮询间隔（秒）：后台点按钮只写库，调度侧按这个间隔认领，默认 3 秒。
    /// </summary>
    public int ManualPollSeconds { get; set; } = 3;

    /// <summary>Quartz 线程池并发上限。</summary>
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>
    /// 会话校验结果的缓存秒数：本服务只验签、看不到 BaseCore 的登录缓存，
    /// 所以要定期回问 <c>POST /api/Auth/Session</c> 才知道「后台是不是已经退出登录了」。
    /// 默认 15 秒（退出登录最多这么久就对本服务全面生效）；设 0 表示每次请求都问。
    /// </summary>
    public int SessionCheckSeconds { get; set; } = 15;

    /// <summary>任务未配置超时时的默认超时（秒）。</summary>
    public int DefaultTimeoutSeconds { get; set; } = 30;

    /// <summary>任务未配置重试次数时的默认值。</summary>
    public int DefaultRetryCount { get; set; }

    /// <summary>旧版调度令牌（直连数据库后不再使用）。</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>旧版租户编码（直连数据库后不再使用）。</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>平台租户编码（拥有平台身份时可跨租户查看任务）。</summary>
    public const string PlatformTenantCode = "PLATFORM";

    /// <summary>拆出监听地址列表。</summary>
    public string[] SplitUrls() =>
        (Urls ?? string.Empty)
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
