using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.SignalR;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 内部 Socket 推送器：给“非 Hub 代码”（登录端点、在线用户控制器、后台巡检任务）用的出口。
/// </summary>
/// <remarks>
/// 一条指令会走两遍：
/// <list type="number">
/// <item>先推<b>本进程</b>登记表里命中的连接（延迟最低）；</item>
/// <item>再发到 Redis 频道上，让<b>其他服务实例</b>把它们各自进程里的连接也踢掉。</item>
/// </list>
/// 单实例部署时第 2 步没人接（自己也按 Source 忽略），行为与从前一致。
/// 返回的条数只统计本进程推送成功的连接——跨实例的条数没有意义（各实例各自为政）。
/// </remarks>
public sealed class InternalSocketNotifier(
    IHubContext<InternalSocketHub> Hub,
    InternalSocketRegistry Registry,
    InternalSocketBackplane Backplane,
    ILogger<InternalSocketNotifier> Logger) : IUiForceLogoutPusher
{
    /// <summary>
    /// 业务层（BaseCore.Base 的「在线用户 / 强制下线」控制器）通过 IUiForceLogoutPusher 调用到这里。
    /// 接口里没有 keepConnectionId（业务层不需要「留一个连接」的场景），这里转给它传 null。
    /// </summary>
    Task<int> IUiForceLogoutPusher.KickUserAsync(string tenantId, decimal userId, string reason)
        => KickUserAsync(tenantId, userId, reason, null);

    /// <summary>
    /// 单点登录：把某个用户在该租户下的旧连接全部踢下线。
    /// 只发消息不主动断链——前端收到 forceLogout 会弹窗并在 5 秒后回登录页，
    /// 服务端令牌同时已被新登录覆盖，旧连接下一个请求就会 401，两层都兜住。
    /// </summary>
    public async Task<int> KickUserAsync(string tenantId, decimal userId, string reason, string? keepConnectionId = null)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0)
        {
            return 0;
        }

        var sent = await SendForceLogoutAsync(Registry.ConnectionsOf(tenantId, userId), keepConnectionId, reason);

        await Backplane.PublishAsync(new InternalSocketCommand
        {
            Kind = InternalSocketCommandKind.KickUser,
            TenantId = tenantId,
            UserId = userId,
            KeepConnectionId = keepConnectionId,
            Reason = reason
        });

        return sent;
    }

    /// <summary>
    /// 单点登录：把同账号<b>其它</b>界面会话踢下线，保留本次刚建立的那一份。
    /// </summary>
    /// <remarks>
    /// 登录端点必须用这个方法而不是 <see cref="KickUserAsync(string, decimal, string, string?)"/>：
    /// 登录时新页面的 SignalR 连接通常还没建起来，但那台机器上「同一个浏览器旧标签页/另一台浏览器」
    /// 的连接可能已经登记过了；按 sessionId 保留可以确保新登录的空窗期不会被自己推下去。
    /// </remarks>
    public async Task<int> KickOtherSessionsAsync(string tenantId, decimal userId, string? keepSessionId, string reason)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0)
        {
            return 0;
        }

        var targets = Registry.ConnectionsOf(tenantId, userId)
            .Where(x => string.IsNullOrWhiteSpace(keepSessionId)
                        || !string.Equals(x.SessionId, keepSessionId, StringComparison.Ordinal))
            .ToList();

        var sent = await SendForceLogoutAsync(targets, null, reason);

        await Backplane.PublishAsync(new InternalSocketCommand
        {
            Kind = InternalSocketCommandKind.KickUser,
            TenantId = tenantId,
            UserId = userId,
            KeepSessionId = keepSessionId,
            Reason = reason
        });

        return sent;
    }

    /// <summary>
    /// 设备级单账号：把「某个界面会话」的连接踢下线。
    /// 同一台设备上换了另一个账户登录时调用——旧账户的会话已被服务端删除，
    /// 这里再把旧页面上的连接通知下线，用户立刻看到“已在其它账号登录”的提示。
    /// </summary>
    public async Task<int> KickSessionAsync(string sessionId, string reason)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return 0;
        }

        var sent = await SendForceLogoutAsync(Registry.ConnectionsOfSession(sessionId), null, reason);

        await Backplane.PublishAsync(new InternalSocketCommand
        {
            Kind = InternalSocketCommandKind.KickSession,
            SessionId = sessionId,
            Reason = reason
        });

        return sent;
    }

    /// <summary>给一个租户下的所有在线界面推业务消息。</summary>
    public async Task BroadcastAsync(string tenantId, InternalSocketMessage message)
    {
        message.Time = DateTime.Now;
        await Hub.Clients.Group(InternalSocketHub.TenantGroup(tenantId)).SendAsync("ReceiveMessage", message);

        await Backplane.PublishAsync(new InternalSocketCommand
        {
            Kind = InternalSocketCommandKind.Broadcast,
            TenantId = tenantId,
            Message = message
        });
    }

    /// <summary>给指定用户推业务消息（用于“我的通知”这类点对点场景）。</summary>
    public async Task SendToUserAsync(string tenantId, decimal userId, InternalSocketMessage message)
    {
        message.Time = DateTime.Now;
        await Hub.Clients.Group(InternalSocketHub.UserGroup(tenantId, userId)).SendAsync("ReceiveMessage", message);

        await Backplane.PublishAsync(new InternalSocketCommand
        {
            Kind = InternalSocketCommandKind.SendToUser,
            TenantId = tenantId,
            UserId = userId,
            Message = message
        });
    }

    /// <summary>
    /// 跨实例指令的落地：<b>只处理本进程里</b>的连接。
    /// 由 <see cref="InternalSocketBackplaneRelay"/> 在收到别的实例的广播时调用。
    /// </summary>
    public async Task DeliverLocalAsync(InternalSocketCommand command)
    {
        switch (command.Kind)
        {
            case InternalSocketCommandKind.KickUser:
                if (!string.IsNullOrWhiteSpace(command.TenantId) && command.UserId is > 0)
                {
                    var targets = Registry.ConnectionsOf(command.TenantId!, command.UserId!.Value)
                        .Where(x => string.IsNullOrWhiteSpace(command.KeepSessionId)
                                    || !string.Equals(x.SessionId, command.KeepSessionId, StringComparison.Ordinal))
                        .ToList();

                    await SendForceLogoutAsync(
                        targets,
                        command.KeepConnectionId,
                        command.Reason ?? DefaultReason);
                }

                break;

            case InternalSocketCommandKind.KickSession:
                if (!string.IsNullOrWhiteSpace(command.SessionId))
                {
                    await SendForceLogoutAsync(
                        Registry.ConnectionsOfSession(command.SessionId!),
                        null,
                        command.Reason ?? DefaultReason);
                }

                break;

            case InternalSocketCommandKind.Broadcast:
                if (!string.IsNullOrWhiteSpace(command.TenantId) && command.Message is not null)
                {
                    await Hub.Clients.Group(InternalSocketHub.TenantGroup(command.TenantId!))
                        .SendAsync("ReceiveMessage", command.Message);
                }

                break;

            case InternalSocketCommandKind.SendToUser:
                if (!string.IsNullOrWhiteSpace(command.TenantId) && command.UserId is > 0 && command.Message is not null)
                {
                    await Hub.Clients.Group(InternalSocketHub.UserGroup(command.TenantId!, command.UserId!.Value))
                        .SendAsync("ReceiveMessage", command.Message);
                }

                break;
        }
    }

    /// <summary>没有给原因时的默认文案</summary>
    private const string DefaultReason = "您的登录状态已失效，请重新登录。";

    /// <summary>给一批连接推 forceLogout（跳过 keepConnectionId，可选）</summary>
    private async Task<int> SendForceLogoutAsync(
        IReadOnlyList<InternalSocketRegistry.ConnectionInfo> targets,
        string? keepConnectionId,
        string reason)
    {
        if (targets.Count == 0)
        {
            return 0;
        }

        var sent = 0;
        foreach (var target in targets)
        {
            if (!string.IsNullOrEmpty(keepConnectionId)
                && string.Equals(target.ConnectionId, keepConnectionId, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                await Hub.Clients.Client(target.ConnectionId).SendAsync("forceLogout", new
                {
                    reason,
                    // 落点用 /admin/logout?expired=1：强踢之后服务端会话已经不可用，浏览器 Cookie 却可能还在。
                    // 直接去 /admin/login 会被「已登录还打开登录页」的规则送回后台，后台再 401 → 重复弹窗；
                    // /admin/logout 会清残留会话、登录 Cookie 与设备 Cookie，再停在 /admin/login?logout=1 的表单页。
                    redirect = "/admin/logout?expired=1",
                    time = DateTime.Now
                });
                sent++;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "推送强制下线失败：{ConnectionId}", target.ConnectionId);
            }
        }

        return sent;
    }
}
