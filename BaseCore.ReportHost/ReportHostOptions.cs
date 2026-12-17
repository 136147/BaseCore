namespace BaseCore.ReportHost;

/// <summary>
/// 报表服务宿主选项（配置节 <c>ReportHost</c>）。
/// </summary>
/// <remarks>
/// 与打印服务（<c>BaseCore.PrintHost</c>）、调度服务（<c>BaseCore.JobHost</c>）一样随宿主发布到子目录，
/// 由 <c>ReportHost:Launch=true</c> 拉起；子进程的开关与地址用命令行参数覆盖，
/// 所以发布目录里的 <c>reporthost.appsettings.json</c> 保持默认 <c>Enabled=false</c> 也能跑。
/// </remarks>
public sealed class ReportHostOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "ReportHost";

    /// <summary>是否启用本服务（false 时进程打三行提示直接退出）。</summary>
    public bool Enabled { get; set; }

    /// <summary>监听地址，多个用 <c>;</c> 分隔。</summary>
    public string Urls { get; set; } = "http://127.0.0.1:5499";

    /// <summary>BaseCore 站点地址：报表与数据集接口都转发到这里由它鉴权。</summary>
    public string BaseCoreBaseUrl { get; set; } = "http://127.0.0.1:5199";

    /// <summary>
    /// 发给浏览器的 BaseCore 站点地址（<c>/api/host-info</c> 下发给 <c>app.js</c> 用来拼登录/返回后台/退出登录）。
    /// 留空 = 按请求现算；只有「本服务拆成独立端口/独立域名对外、请求里读不出主应用站点」时才写死，如 <c>http://ywz136147.top</c>。
    /// </summary>
    /// <remarks>与 <see cref="BaseCoreBaseUrl"/> 分工：那个是**进程内 /api/** 转发**用的（保持回环最快），这个是**浏览器跳转**用的。</remarks>
    public string? BrowserBaseUrl { get; set; }

    /// <summary>转发超时（秒）。</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// 允许转发的接口前缀白名单。
    /// </summary>
    /// <remarks>
    /// 这是「只转发报表相关接口」的边界：报表服务的代理不做鉴权，一旦放开任意路径，
    /// 就等于给 BaseCore 开了一个匿名入口（令牌仍要有效，但没必要扩大攻击面）。
    /// 默认留空，取 <see cref="DefaultApiPrefixes"/>；配置里显式写了就以配置为准。
    /// 这里的初始值必须是空数组：配置绑定对数组是**追加**，给默认值会导致配置项 + 默认项翻倍。
    /// </remarks>
    public string[] AllowedApiPrefixes { get; set; } = [];

    /// <summary>内置的转发白名单（配置没写时使用）。</summary>
    /// <remarks>
    /// <c>/api/UiProfile</c> 是页头「当前用户」用的：报表服务没有自己的会话，身份只能拿浏览器里的
    /// 令牌回 BaseCore 取（<c>UiProfile/Load</c> 本来就免权限码，见 <c>JwtHandler.SelfServiceControllers</c>）。
    /// <c>/api/auth/logout</c> 给页头「退出」用：只放行登出这一个动作，不放开整个 <c>/api/auth</c>，
    /// 否则等于把登录接口也搬到代理上。
    /// <c>/api/SysReportShare</c> 是工作台列表里的「分享」按钮（登录态，权限码 <c>sys_report:upd</c>）；
    /// <c>/api/ReportShare</c> 是分享链接页自己的取数接口（<c>[AllowAnonymous]</c>，只认令牌，
    /// 不认报表编码/主键——见 <c>ReportShareController</c>）。
    /// 两个 <c>/api/File/*ReportBackground</c> 只放行背景图的上传与删除（报表设计器「画布设置 → 背景」用的），
    /// 不要写成 <c>/api/File</c>：那会把文件列表、任意下载/删除也搬到报表服务上。
    /// </remarks>
    public static readonly string[] DefaultApiPrefixes =
    [
        "/api/SysReport",
        "/api/SysReportShare",
        "/api/ReportShare",
        "/api/SysDbConnection",
        "/api/UiDict",
        "/api/UiProfile",
        "/api/File/UploadReportBackground",
        "/api/File/DelReportBackground",
        "/api/auth/logout"
    ];

    /// <summary>实际生效的白名单（配置优先，其次内置）。</summary>
    public string[] EffectiveApiPrefixes()
        => AllowedApiPrefixes.Length > 0 ? AllowedApiPrefixes : DefaultApiPrefixes;

    /// <summary>按 <c>Urls</c> 拆出监听地址（过滤空项）。</summary>
    public string[] SplitUrls()
        => Urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>请求路径是否在白名单内（前缀匹配，忽略大小写）。</summary>
    public bool IsAllowedPath(string path)
        => EffectiveApiPrefixes().Any(prefix =>
            !string.IsNullOrWhiteSpace(prefix)
            && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
