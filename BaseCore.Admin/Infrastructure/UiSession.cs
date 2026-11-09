namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面会话：浏览器只拿 HttpOnly Cookie 里的 opaque sid，JWT 只存在于服务端 Redis。
    /// </summary>
    /// <remarks>
    /// 这样前端脚本永远拿不到令牌（XSS 也偷不走），而且令牌过期时可以在服务端静默续期，
    /// 不需要把 <c>access-token</c> 响应头再回传给浏览器。
    /// </remarks>
    public class UiSession
    {
        /// <summary>框架签发的 JWT</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>刷新令牌</summary>
        public string? RefreshToken { get; set; }

        /// <summary>令牌过期时间（UTC）</summary>
        public DateTime ExpiresAtUtc { get; set; }

        /// <summary>用户ID</summary>
        public decimal UserId { get; set; }

        /// <summary>登录账号</summary>
        public string? Account { get; set; }

        /// <summary>显示名（昵称优先）</summary>
        public string? DisplayName { get; set; }

        /// <summary>租户编码（平台用户为 PLATFORM）</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>租户名称（界面顶栏展示）</summary>
        public string? TenantName { get; set; }

        /// <summary>设备类型（1=Web 2=Ios 3=Android 4=Pc）</summary>
        public int DeviceType { get; set; } = 1;

        /// <summary>是否平台身份（决定进入 /admin/plat/* 还是 /admin/sys/*）</summary>
        public bool IsPlatformUser { get; set; }

        /// <summary>是否超级管理员（全量菜单 + 跳过按钮权限码判断）</summary>
        public bool IsSuperAdmin { get; set; }

        /// <summary>权限码（如 sys_user:add），按钮级显示判断用</summary>
        public List<string> PermissionCodes { get; set; } = new();

        /// <summary>导航树缓存（登录后由 MyMenus 拉取一次，避免每次切页都请求）</summary>
        public List<MenuTreeOut> Menus { get; set; } = new();
    }
}
