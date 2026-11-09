namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面认证方案/策略常量与页面特性。
    /// </summary>
    /// <remarks>
    /// Furion 的 <c>AddJwt()</c> 已经把默认认证方案钉成 JwtBearer
    /// （见 Furion.Extras.Authentication.JwtBearer 的 JWTAuthorizationServiceCollectionExtensions），
    /// 所以在它之后再加一个 PolicyScheme 作为默认方案，按请求路径分流：
    /// 界面路径走 Cookie，其余（API）仍走 JWT。
    /// </remarks>
    public static class UiAuthentication
    {
        /// <summary>界面 Cookie 方案</summary>
        public const string Scheme = "BaseCore.UI";

        /// <summary>按路径转发的智能方案（全局默认方案）</summary>
        public const string SmartScheme = "BaseCore.Smart";

        /// <summary>平台身份策略（只允许 IsPlatformUser=true 的登录）</summary>
        public const string PlatformPolicy = "BaseCore.PlatformUser";

        /// <summary>租户身份策略（不允许平台用户进入租户区）</summary>
        public const string TenantPolicy = "BaseCore.TenantUser";

        /// <summary>权限码 Claim 类型（按钮级显示判断用）</summary>
        public const string PermissionClaim = "permission";
    }

    /// <summary>
    /// 平台区页面：[Authorize] + 平台身份要求。
    /// 注意：Razor 组件上的授权不能指定 AuthenticationSchemes（组件框架会抛
    /// “Authentication schemes cannot be specified for components”），所以这里只挂策略；
    /// 身份本身由默认智能方案按路径转发到界面 Cookie 方案得来。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class UiPlatformAuthorizeAttribute : AuthorizeAttribute
    {
        public UiPlatformAuthorizeAttribute()
        {
            Policy = UiAuthentication.PlatformPolicy;
        }
    }

    /// <summary>
    /// 租户区页面：[Authorize] + 租户身份要求（同样不能指定 AuthenticationSchemes）
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class UiTenantAuthorizeAttribute : AuthorizeAttribute
    {
        public UiTenantAuthorizeAttribute()
        {
            Policy = UiAuthentication.TenantPolicy;
        }
    }
}
