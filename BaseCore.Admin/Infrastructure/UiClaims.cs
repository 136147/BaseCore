namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面会话用到的 Claim 名称（与框架的 TokenEnum 常量取值保持一致，但本包不引用框架程序集）
    /// </summary>
    public static class UiClaims
    {
        /// <summary>
        /// 界面会话标识（Cookie 里只放这个 opaque id，真正的 JWT 存在服务端 Redis）。
        /// 取值必须与框架的 <c>BaseCore.TokenEnum.UiSessionId</c> 一致——框架的接口授权管道靠它识别
        /// “这是管理界面身份，不走 JWT 校验”，改了一边等于把管理后台打回 401。
        /// </summary>
        public const string SessionId = "ui_sid";

        /// <summary>用户ID</summary>
        public const string UserId = "UserId";

        /// <summary>租户编码（平台用户为 PLATFORM）</summary>
        public const string TenantId = "TenantId";

        /// <summary>设备类型（1=Web 2=Ios 3=Android 4=Pc）</summary>
        public const string DeviceType = "DeviceType";

        /// <summary>是否平台用户</summary>
        public const string IsPlatformUser = "IsPlatformUser";

        /// <summary>是否超级管理员</summary>
        public const string IsSuperAdmin = "IsSuperAdmin";
    }
}
