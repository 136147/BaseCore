using System.Reflection;

namespace BaseCore.Admin
{
    /// <summary>
    /// 后台界面的接线选项（宿主在 <c>AddBaseCoreAdmin()</c> 里配置）
    /// </summary>
    public sealed class BaseCoreAdminOptions
    {
        /// <summary>界面的路由前缀（默认 <c>/admin</c>），页面地址 = 前缀 + 菜单 Path</summary>
        public string RoutePrefix { get; set; } = "/admin";

        /// <summary>
        /// 业务页面的程序集：宿主把自己的 Razor 类库（业务页面）加进来，
        /// 后台的路由器（<c>Routes.razor</c>）就会把里面的 <c>@page</c> 组件一起纳入发现范围。
        /// </summary>
        /// <remarks>
        /// 框架只提供「外壳 + 通用组件（EntityCrud 等）」，业务页面属于业务系统自己，
        /// 不应该写进 BaseCore.Admin 包。用法：
        /// <code>
        /// builder.Services.AddBaseCoreAdmin(o =&gt; o.PageAssemblies.Add(typeof(MyPage).Assembly));
        /// </code>
        /// 页面里的 <c>@page</c> 地址仍要带 <c>/admin</c> 前缀（与内置页一致，例如 <c>/admin/pm/patient</c>）；
        /// 安全上下文（Cookie 会话、UiApiClient、权限码）全部沿用外壳，页面只需注入通用组件即可。
        /// </remarks>
        public IList<Assembly> PageAssemblies { get; } = new List<Assembly>();

        /// <summary>
        /// 业务页面的中文页签标题：键是完整路径（含 <see cref="RoutePrefix"/>，如 <c>/admin/pm/record/edit</c>），值是中文名。
        /// </summary>
        /// <remarks>
        /// 带主键或查询参数的业务页在菜单里只有列表页（<c>/admin/pm/record</c>），精确匹配必然落空，
        /// 页签会显示成 <c>pm/record/edit</c> 这种英文路径串。
        /// 菜单本身修不了（菜单查询只返回可见页签），所以在这里登记，外壳算标题时优先于内置兜底表。
        /// <code>
        /// o.PageTitles["/admin/pm/record/edit"] = "医案录入";
        /// </code>
        /// </remarks>
        public IDictionary<string, string> PageTitles { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 界面调用框架 API 的基地址；为空则自动取 Kestrel 监听地址的回环形式。
        /// 部署在容器/反向代理后面时建议显式配置，例如 <c>http://127.0.0.1:8080</c>。
        /// </summary>
        public string? ApiBaseUrl { get; set; }

        /// <summary>调用框架 API 的超时（秒）</summary>
        public int ApiTimeoutSeconds { get; set; } = 60;

        /// <summary>界面会话空闲过期（分钟），与 Redis 登录缓存互相独立</summary>
        public int SessionIdleMinutes { get; set; } = 120;

        /// <summary>界面 Cookie 名称（只承载 opaque 会话 ID，不含令牌）</summary>
        public string CookieName { get; set; } = "BaseCore.Admin.Session";

        /// <summary>
        /// 设备标识 Cookie 名称（HttpOnly，只承载随机设备 ID）。
        /// 同一浏览器（同域名、跨标签页）共用一个值，后端据此保证「一台设备同时只允许登录一个账户」。
        /// </summary>
        public string DeviceCookieName { get; set; } = "BaseCore.Admin.Device";

        /// <summary>设备标识 Cookie 的有效期（天）</summary>
        public int DeviceCookieDays { get; set; } = 365;

        /// <summary>
        /// 登录页是否按设备自动恢复上次的登录：打开登录页时，若这台设备（设备 Cookie）上的会话
        /// 仍然在线（框架 API 探活通过），就直接跳进对应后台，不再要求重新输入账号密码。
        /// 想换账号时访问一次 <c>登录页?switch=1</c> 即可绕过。
        /// </summary>
        public bool ResumeDeviceSession { get; set; } = true;

        /// <summary>
        /// 是否启用「界面会话巡检」后台任务：发现连接还挂着、但界面会话已经过期的页面，
        /// 主动经 SignalR 推 <c>forceLogout</c>，前端弹「登录状态已失效」并在 5 秒后回登录页（默认开）。
        /// </summary>
        public bool SessionWatchdogEnabled { get; set; } = true;

        /// <summary>
        /// 会话巡检间隔（秒，默认 15；小于等于 0 时按 15 执行）。间隔越短发现问题越快，代价是 Redis 读越多。
        /// </summary>
        public int SessionWatchdogSeconds { get; set; } = 15;
    }
}
