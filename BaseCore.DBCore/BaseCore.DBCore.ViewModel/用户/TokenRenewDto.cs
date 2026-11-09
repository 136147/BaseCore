namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 令牌续期请求体
    /// </summary>
    /// <remarks>
    /// 为什么不复用 Furion 的 <c>AutoRefreshToken</c>：那条路径只在“访问令牌已经过期”时才生效，
    /// 而且新令牌是塞在响应头里回传的。界面在服务端调用接口时很难稳定、及时地拿到响应头，
    /// 于是会出现“令牌过期后第一次请求 401、页面被踢回登录页”的现象。
    /// 这里显式提供续期接口：访问令牌有效就按它的 claim 重新签发，已过期则校验刷新令牌与访问令牌的配对关系，
    /// 续期后直接返回新的一对令牌，由调用方（管理界面服务端会话）保存。
    /// </remarks>
    public class TokenRenewDto
    {
        /// <summary>
        /// 访问令牌（可以已过期，但必须能解析出身份 claim）
        /// </summary>
        public string? AccessToken { get; set; }

        /// <summary>
        /// 刷新令牌（与访问令牌必须配对）
        /// </summary>
        public string? RefreshToken { get; set; }
    }

    /// <summary>
    /// 令牌续期结果
    /// </summary>
    public class TokenRenewResult
    {
        /// <summary>
        /// 新的访问令牌
        /// </summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// 新的刷新令牌
        /// </summary>
        public string? RefreshToken { get; set; }

        /// <summary>
        /// 新访问令牌有效期（分钟）
        /// </summary>
        public int ExpiredTime { get; set; }
    }
}
