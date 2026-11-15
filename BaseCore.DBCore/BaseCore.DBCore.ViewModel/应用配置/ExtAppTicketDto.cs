using System;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 创建一次性票据的请求（由后台前端在打开外部页面前调用，需登录态）
    /// </summary>
    public class ExtAppTicketCreateRequest
    {
        /// <summary>
        /// 应用编码（菜单的所属应用；为空表示当前站点）
        /// </summary>
        public string? AppCode { get; set; }

        /// <summary>
        /// 菜单编码（用于审计与目标页面自检，可为空）
        /// </summary>
        public string? MenuCode { get; set; }
    }

    /// <summary>
    /// 创建一次性票据的结果
    /// </summary>
    public class ExtAppTicketCreateResult
    {
        /// <summary>
        /// 一次性票据（base64url，随机 32 字节）
        /// </summary>
        public string Ticket { get; set; } = string.Empty;

        /// <summary>
        /// 票据有效期（秒）
        /// </summary>
        public int ExpiresInSeconds { get; set; }

        /// <summary>
        /// 票据绑定的来源（scheme://host:port），兑换时请求头 Origin 必须与它一致
        /// </summary>
        public string TargetOrigin { get; set; } = string.Empty;

        /// <summary>
        /// 应用主页路径（SYS_APP.HOMEPATH，相对 TargetOrigin 的站内路径，如 /print、/jobs；空 = 站点根 /）
        /// </summary>
        /// <remarks>
        /// 「登录页只带应用编码」（/admin/login?app=printhost）那条链路的落点：票据桥签完票
        /// 302 到 TargetOrigin + HomePath，所以换主页只改应用配置，不用改任何前端脚本。
        /// </remarks>
        public string HomePath { get; set; } = string.Empty;

        /// <summary>
        /// 兑换接口地址（相对当前站点）
        /// </summary>
        public string ExchangeUrl { get; set; } = string.Empty;

        /// <summary>
        /// 签发时间（Unix 毫秒）
        /// </summary>
        public long IssuedAt { get; set; }
    }

    /// <summary>
    /// 票据兑换请求（外部前端页面调用，匿名）
    /// </summary>
    public class ExtAppTicketExchangeRequest
    {
        /// <summary>
        /// 一次性票据
        /// </summary>
        public string? Ticket { get; set; }
    }

    /// <summary>
    /// 票据兑换结果
    /// </summary>
    public class ExtAppTicketExchangeResult
    {
        /// <summary>
        /// 访问令牌（Authorization: Bearer {Token}）
        /// </summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// 令牌类型，固定 Bearer
        /// </summary>
        public string TokenType { get; set; } = "Bearer";

        /// <summary>
        /// 令牌剩余有效期（秒）
        /// </summary>
        public int ExpiresInSeconds { get; set; }

        /// <summary>
        /// 用户主键
        /// </summary>
        public decimal UserId { get; set; }

        /// <summary>
        /// 用户账号
        /// </summary>
        public string? UserName { get; set; }

        /// <summary>
        /// 租户编码
        /// </summary>
        public string? TenantId { get; set; }

        /// <summary>
        /// 应用编码
        /// </summary>
        public string? AppCode { get; set; }

        /// <summary>
        /// 菜单编码
        /// </summary>
        public string? MenuCode { get; set; }
    }

    /// <summary>
    /// 票据在 Redis 中的载荷（短时、单次、绑定应用与来源）
    /// </summary>
    public class ExtAppTicketPayload
    {
        public string AppCode { get; set; } = string.Empty;

        public string? MenuCode { get; set; }

        /// <summary>
        /// 绑定的来源（兑换时校验 Origin）
        /// </summary>
        public string TargetOrigin { get; set; } = string.Empty;

        public decimal UserId { get; set; }

        public string? UserName { get; set; }

        public string TenantId { get; set; } = string.Empty;

        /// <summary>
        /// 会话访问令牌（当前认证模型下唯一可用的令牌，见文档「为什么兑换出来的仍是会话令牌」）
        /// </summary>
        public string Token { get; set; } = string.Empty;

        public long IssuedAt { get; set; }

        public DateTimeOffset ExpiresAt { get; set; }
    }
}
