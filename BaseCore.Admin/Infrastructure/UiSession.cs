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

        /// <summary>
        /// 头像地址（顶栏右上角那个圆形头像；空则用显示名首字兜底）
        /// </summary>
        /// <remarks>
        /// 登录时从 SYS_USER.AVATARURL 带进来，用户在「个人信息」里改完会用会话存储覆盖一次；
        /// 不做成每次请求都读库——顶栏每个页面都要渲染，多一次查询不值当。
        /// </remarks>
        public string? AvatarUrl { get; set; }

        /// <summary>租户编码（平台用户为 PLATFORM）</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>租户名称（界面顶栏展示）</summary>
        public string? TenantName { get; set; }

        /// <summary>
        /// 租户所属物料行业编码（PLAT_MATERIAL_INDUSTRY.CODE；平台身份或租户未指定时为空）
        /// </summary>
        /// <remarks>
        /// 登录时从租户行带进来，供租户侧「选物料」的页面做默认过滤：物料 / 物料分类 / 物料属性
        /// 都按 <c>IndustryCode</c> 归集，空表示不筛（不按行业过滤，能看到平台维护的全部公共数据）。
        /// 这是默认筛选口径、不是权限边界，所以服务端仍要按真实条件校验，别拿它当隔离条件。
        /// 平台管理员事后改了租户行业，用户下次登录才会生效（会话里是快照）。
        /// </remarks>
        public string? MaterialIndustryCode { get; set; }

        /// <summary>设备类型（1=Web 2=Ios 3=Android 4=Pc）</summary>
        public int DeviceType { get; set; } = 1;

        /// <summary>是否平台身份（决定进入 /admin/plat/* 还是 /admin/sys/*）</summary>
        public bool IsPlatformUser { get; set; }

        /// <summary>是否超级管理员（全量菜单 + 跳过按钮权限码判断）</summary>
        public bool IsSuperAdmin { get; set; }

        /// <summary>权限码（如 sys_user:add），按钮级显示判断用</summary>
        public List<string> PermissionCodes { get; set; } = new();

        /// <summary>
        /// 被「是否可见」关掉的按钮权限码（如 <c>sys_number_log:del</c>）
        /// </summary>
        /// <remarks>
        /// 超级管理员的按钮显隐是「直接放行」的（不看 <see cref="PermissionCodes"/>），
        /// 所以菜单管理里关掉按钮的「是否可见」后，界面要靠这份黑名单把它压下去，
        /// 服务端也按同一份语义拒绝调用（见 JwtHandler 的按钮可见性校验）。
        /// </remarks>
        public List<string> HiddenPermissionCodes { get; set; } = new();

        /// <summary>导航树缓存（登录后由 MyMenus 拉取一次，避免每次切页都请求）</summary>
        public List<MenuTreeOut> Menus { get; set; } = new();

        /// <summary>
        /// 登录后的默认落点（平台/租户配置里配的「默认打开菜单页签」，含路由前缀，如 /admin/sys/user）
        /// </summary>
        /// <remarks>
        /// 登录时按品牌配置算好写进会话；空或不是站内绝对路径时，各跳转点仍回落到首页。
        /// 只影响「登录后先打开哪一页」，不改变首页页签本身的语义。
        /// </remarks>
        public string? HomePath { get; set; }
    }
}
