namespace BaseCore.PrintHost;

/// <summary>
/// 打印服务（BaseCore.PrintHost）的配置。
/// </summary>
/// <remarks>
/// <para>
/// 与定时任务服务（BaseCore.JobHost）不同，打印宿主**不直连数据库**：打印模板、任务、模板文件都归 BaseCore，
/// 这里只做「界面 + 预览 + 打印」，所有数据通过 HTTP 调 BaseCore 的接口（带当前用户的令牌）。
/// 这样模板表、文件表、权限码只有一份实现，打印宿主可以随便拷到别的机器上跑。
/// </para>
/// <para>配置节名 <c>PrintHost</c>；由 BaseCore 拉起时（<c>PrintHost:Launch=true</c>）用命令行参数覆盖。</para>
/// </remarks>
public sealed class PrintHostOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "PrintHost";

    /// <summary>是否启用（false 时进程打印三行提示后直接退出）。</summary>
    public bool Enabled { get; set; }

    /// <summary>是否随 BaseCore 进程内启动（与 <see cref="Launch"/> 二选一）。</summary>
    public bool AutoStart { get; set; }

    /// <summary>是否由 BaseCore 拉起独立子进程（推荐：单机部署只拷一个目录）。</summary>
    public bool Launch { get; set; }

    /// <summary>被拉起时，子进程发布目录相对 BaseCore 发布根目录的文件夹名。</summary>
    public string LaunchFolder { get; set; } = "Print";

    /// <summary>对外访问地址（后台生成 iframe / 新窗口地址时用它拼站点前缀）。</summary>
    public string PublicUrl { get; set; } = "http://127.0.0.1:5399";

    /// <summary>独立监听地址（分号分隔，留空用框架默认）。</summary>
    public string? Urls { get; set; } = "http://127.0.0.1:5399";

    /// <summary>BaseCore 站点地址（打印模板/任务接口都在它上面）。</summary>
    public string BaseCoreBaseUrl { get; set; } = "http://127.0.0.1:5199";

    /// <summary>
    /// 发给浏览器的 BaseCore 站点地址（退出登录、登录页跳转用）。留空 = 按请求现算（同站/反代前缀形态都不用配）；
    /// 只有「本服务拆成独立端口/独立域名对外、请求里读不出主应用站点」时才写死，如 <c>http://ywz136147.top</c>。
    /// </summary>
    /// <remarks>与 <see cref="BaseCoreBaseUrl"/> 分工：那个是**进程内 HTTP 调用**用的（保持回环最快），这个是**浏览器跳转**用的。</remarks>
    public string? BrowserBaseUrl { get; set; }

    /// <summary>JWT 公钥文件（相对程序目录；由 BaseCore 发布时一起拷过来）。</summary>
    public string JwtFile { get; set; } = "jwt.json";

    /// <summary>
    /// 会话存活回问间隔（秒）：本服务只验签、看不到 BaseCore 的登录缓存，
    /// 所以每隔这么久回问一次 <c>POST /api/Auth/Session</c>；0 = 每次请求都问。默认 15 秒。
    /// </summary>
    public int SessionCheckSeconds { get; set; } = 15;

    /// <summary>平台租户编码。</summary>
    public string PlatformTenantCode { get; set; } = DefaultPlatformTenantCode;

    /// <summary>平台租户编码的默认值（静态方法里不注入选项时用）。</summary>
    public const string DefaultPlatformTenantCode = "PLATFORM";

    /// <summary>待打印任务轮询间隔（秒）：页面里的 JS 按这个间隔问一次 <c>/api/print/tasks/pending</c>。</summary>
    public int PollSeconds { get; set; } = 5;

    /// <summary>单次轮询最多取几条待打印任务。</summary>
    public int PendingBatchSize { get; set; } = 20;

    /// <summary>调 BaseCore 的超时（秒）。</summary>
    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>把 <see cref="Urls"/> 拆成监听地址数组。</summary>
    public string[] SplitUrls()
    {
        var text = (Urls ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return [];
        }

        return text
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
