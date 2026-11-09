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
