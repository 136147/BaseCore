using BaseCore.DBCore.ViewModel;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 消息中心站内信 → 后台内部 Socket 的适配器。
/// </summary>
/// <remarks>
/// <para>跨层约束：消息中心在 <c>BaseCore.Messaging</c>，不能反向引用 <c>BaseCore.Admin</c>；
/// 所以推送接口 <see cref="IMessagePushNotifier"/> 定义在 <c>BaseCore.DBCore.ViewModel</c>，
/// 由界面层（本工程）实现并注册（见 <c>AddBaseCoreAdmin</c>）。</para>
/// <para>推送走现有的 <c>ReceiveMessage</c> 事件（<see cref="InternalSocketNotifier.SendToUserAsync"/>）：
/// 浏览器顶栏通知栏收到后刷新未读数/列表，不新增 SignalR 连接。</para>
/// </remarks>
public sealed class InternalSocketMessagePushNotifier(
    InternalSocketNotifier notifier,
    ILogger<InternalSocketMessagePushNotifier> logger) : IMessagePushNotifier
{
    /// <inheritdoc />
    public async Task PushAsync(string tenantId, decimal userId, MessagePushPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var extra = new Dictionary<string, string>
        {
            ["messageId"] = payload.MessageId.ToString(),
            ["unreadCount"] = payload.UnreadCount.ToString()
        };

        if (!string.IsNullOrWhiteSpace(payload.SenderName))
        {
            extra["senderName"] = payload.SenderName!;
        }

        if (!string.IsNullOrWhiteSpace(payload.LinkPath))
        {
            extra["linkPath"] = payload.LinkPath!;
        }

        if (!string.IsNullOrWhiteSpace(payload.LinkQuery))
        {
            extra["linkQuery"] = payload.LinkQuery!;
        }

        var message = new InternalSocketMessage
        {
            Type = "message",
            Text = payload.Title,
            Redirect = BuildRedirect(payload.LinkPath, payload.LinkQuery),
            Extra = extra
        };

        try
        {
            await notifier.SendToUserAsync(tenantId, userId, message);
        }
        catch (Exception ex)
        {
            // 推送失败不能影响落库（消费端只记告警，下次打开页面仍能看到未读）
            logger.LogWarning(ex, "[消息中心] 站内信推送 SignalR 失败：tenant={TenantId} user={UserId} message={MessageId}",
                tenantId, userId, payload.MessageId);
        }
    }

    /// <summary>拼跳转地址：站内页面用「/admin/...?query」，外链原样。</summary>
    private static string? BuildRedirect(string? linkPath, string? linkQuery)
    {
        if (string.IsNullOrWhiteSpace(linkPath))
        {
            return null;
        }

        var path = linkPath.Trim();

        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        if (string.IsNullOrWhiteSpace(linkQuery))
        {
            return path;
        }

        var query = linkQuery.Trim().TrimStart('?');
        return path.Contains('?', StringComparison.Ordinal) ? $"{path}&{query}" : $"{path}?{query}";
    }
}
