namespace BaseCore.DBCore.ViewModel;

/// <summary>订阅页「按用户查看」的搜索对象。</summary>
public class SysMessageSubscriberViewSearchDto : BaseSearch
{
    /// <summary>用户账号/昵称/手机号关键字。</summary>
    public string? Keyword { get; set; }

    /// <summary>租户编码（平台管理员按租户查）。</summary>
    public string? TenantCode { get; set; }
}

/// <summary>订阅页「按用户查看」的行（视图模型：SYS_USER 投影 + 订阅数，没有同名实体）。</summary>
public class SysMessageSubscriberViewDto
{
    /// <summary>用户 ID。</summary>
    public decimal UserId { get; set; }

    /// <summary>账号。</summary>
    public string? UserName { get; set; }

    /// <summary>昵称。</summary>
    public string? NickName { get; set; }

    /// <summary>邮箱。</summary>
    public string? Email { get; set; }

    /// <summary>手机号。</summary>
    public string? Phone { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>该用户已订阅的主题数。</summary>
    public int SubscriptionCount { get; set; }
}
