namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 内部 Socket（SignalR）消息载体。
/// 单独抽一个类而不是匿名对象，是为了前端能稳定读取字段名（camelCase 由 JSON 序列化器统一转）。
/// </summary>
public sealed class InternalSocketMessage
{
    /// <summary>消息类型：notice（普通通知）/ logout（踢下线）/ data（业务数据）。</summary>
    public string Type { get; set; } = "notice";

    /// <summary>正文，前端直接显示。</summary>
    public string? Text { get; set; }

    /// <summary>跳转地址（踢下线时用，空则回登录页）。</summary>
    public string? Redirect { get; set; }

    /// <summary>额外载荷，业务自己约定。</summary>
    public Dictionary<string, string>? Extra { get; set; }

    /// <summary>服务端时间，便于排查乱序。</summary>
    public DateTime Time { get; set; } = DateTime.Now;
}
