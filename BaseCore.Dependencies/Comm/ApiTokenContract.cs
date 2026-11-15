namespace BaseCore
{
    /// <summary>
    /// 接口令牌（外部系统免登录调接口用的长期令牌）在 HTTP 上的线路约定。
    /// </summary>
    /// <remarks>
    /// 前缀同时被「鉴权链」（<c>JwtHandler.GetApiToken</c>，在 BaseCore.Core）与「令牌服务」
    /// （<c>SysApiTokenService</c>，在 BaseCore.Biz.Domain）使用。2026-11 解耦时 Core 不再引用 Biz，
    /// 为了让两侧仍然只有一个来源，常量放在双方都依赖的 BaseCore.Dependencies 里。
    /// </remarks>
    public static class ApiTokenContract
    {
        /// <summary>
        /// 令牌明文前缀：鉴权链只认带此前缀的值（避免与 JWT 混淆，JWT 走原来的链路）。
        /// </summary>
        public const string Scheme = "bcak_";

        /// <summary>
        /// 主要请求头名（也接受 <c>access-token</c> 与 <c>Authorization: Bearer</c> 两种写法）。
        /// </summary>
        public const string Header = "X-Api-Token";
    }
}
