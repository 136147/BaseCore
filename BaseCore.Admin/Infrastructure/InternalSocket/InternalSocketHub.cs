using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 内部 Socket 服务端（SignalR Hub）。
/// 用途：管理与租户界面之间的双向通讯 + 单点登录踢人。
/// 认证沿用后台的 Cookie 身份（Cookie 里只有会话 id，真实 JWT 在服务端），
/// 因此前端连接地址就是 <c>/admin/hub/internal</c>，与页面同源，不需要额外令牌。
/// </summary>
[Authorize]
public sealed class InternalSocketHub(InternalSocketRegistry Registry, UiSessionStore Sessions, BaseCoreAdminOptions Options, ILogger<InternalSocketHub> Logger) : Hub
{
    /// <summary>连接建立：登记身份，加入“租户组”与“用户组”。</summary>
    public override async Task OnConnectedAsync()
    {
        var userId = ReadUserId(Context.User);
        var tenantId = Context.User?.FindFirstValue(UiClaims.TenantId) ?? string.Empty;

        if (userId <= 0 || string.IsNullOrWhiteSpace(tenantId))
        {
            // 没有身份就别让它挂着：直连 WebSocket 绕过页面守卫时会走到这里
            Logger.LogWarning("内部 Socket 拒绝了没有身份的连接：{ConnectionId}", Context.ConnectionId);
            Context.Abort();
            return;
        }

        Registry.Add(new InternalSocketRegistry.ConnectionInfo
        {
            ConnectionId = Context.ConnectionId,
            UserId = userId,
            TenantId = tenantId,
            Account = Context.User?.Identity?.Name ?? string.Empty,
            SessionId = Context.User?.FindFirstValue(UiClaims.SessionId) ?? string.Empty
        });

        await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(tenantId, userId));
        await base.OnConnectedAsync();
    }

    /// <summary>连接断开：清理登记。</summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        Registry.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>握手自检：前端可以用它确认“双向通讯真的通了”。</summary>
    public object WhoAmI() => new
    {
        connectionId = Context.ConnectionId,
        userId = ReadUserId(Context.User),
        tenantId = Context.User?.FindFirstValue(UiClaims.TenantId),
        account = Context.User?.Identity?.Name,
        serverTime = DateTime.Now
    };

    /// <summary>
    /// 页面心跳（复用了这条已有的 SignalR 连接，不额外开 HTTP 接口）。
    /// </summary>
    /// <remarks>
    /// 前端只在「标签页可见 + 最近 5 分钟有鼠标/键盘操作」时每 60 秒调一次：
    /// <list type="bullet">
    /// <item>登记连接的最后活跃时间，巡检据此不再把「页面开着在用」判成空闲；</item>
    /// <item>滑动续期 Redis 里的界面会话（<see cref="UiSessionStore.TouchAsync"/>），
    /// 这样「一直开着页面但没有接口请求」不会掉线；标签页隐藏/长时间无操作就不发心跳，空闲超时照旧生效。</item>
    /// </list>
    /// </remarks>
    public async Task Ping()
    {
        Registry.Touch(Context.ConnectionId);

        var sessionId = Context.User?.FindFirstValue(UiClaims.SessionId);
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        await Sessions.TouchAsync(sessionId, Options.SessionIdleMinutes);
    }

    /// <summary>双向通讯的最小演示：把收到的文本原样回给调用方（带服务端时间）。</summary>
    public string Echo(string text) => $"[{DateTime.Now:HH:mm:ss}] {text}";

    /// <summary>
    /// 广播给同租户的所有在线界面（业务用）。
    /// 只有已认证身份能调用，租户范围从 Claim 取，避免有人拿别人的租户号推消息。
    /// </summary>
    public async Task Broadcast(InternalSocketMessage message)
    {
        var tenantId = Context.User?.FindFirstValue(UiClaims.TenantId) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return;
        }

        message.Time = DateTime.Now;
        await Clients.Group(TenantGroup(tenantId)).SendAsync("ReceiveMessage", message);
    }

    /// <summary>租户组名。</summary>
    public static string TenantGroup(string tenantId) => "tenant:" + tenantId;

    /// <summary>用户组名（同一租户下按用户区分）。</summary>
    public static string UserGroup(string tenantId, decimal userId) => $"user:{tenantId}:{userId}";

    /// <summary>从 Claim 读用户主键：登录时写的是 NameIdentifier，早期版本写 UserId，两种都兼容。</summary>
    private static decimal ReadUserId(ClaimsPrincipal? user)
    {
        var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue(UiClaims.UserId);
        return decimal.TryParse(raw, out var value) ? value : 0m;
    }
}
