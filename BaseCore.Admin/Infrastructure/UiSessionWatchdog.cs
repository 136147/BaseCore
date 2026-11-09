using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 界面会话巡检（后台任务）：发现「连接还挂着、但 Redis 里的界面会话已经过期/被删」的页面，
/// 立刻通过 SignalR 推 <c>forceLogout</c>，前端弹「登录状态已失效」并在 5 秒后回登录页。
/// </summary>
/// <remarks>
/// <para>为什么需要它：框架的 JWT 鉴权只在<b>请求发生时</b>校验（<c>JwtHandler</c> 读 Redis 登录缓存），
/// 界面静置不点任何东西就永远不会 401；会话过期后用户能盯着一个死页面看很久。
/// 这里补上「主动发现 + 主动推送」，用户不用等下一次操作。</para>
/// <para>为什么是多实例安全的：每个实例只巡检<b>自己进程里</b>的连接（<see cref="InternalSocketRegistry"/>），
/// 每个实例都能被自己那份巡检覆盖到，聊天室式的「谁连在我这儿谁归我管」；
/// 不需要全局连接表，也不会出现「A 实例以为连接在 A、其实在 B」的漏踢。
/// 踢人走 <see cref="InternalSocketNotifier.KickSessionAsync"/>，它同时发本地推送和 Redis 广播。</para>
/// <para>幂等：同一个会话只会推一次（记在 <c>_kicked</c> 里），避免每轮巡检都弹一次窗；
/// 会话消失（用户已经跳走/断开）后把标记清掉，字典不会无限增长。</para>
/// </remarks>
public sealed class UiSessionWatchdog(
    InternalSocketNotifier Notifier,
    InternalSocketRegistry Registry,
    UiSessionStore Store,
    BaseCoreAdminOptions Options,
    ILogger<UiSessionWatchdog> Logger) : BackgroundService
{
    /// <summary>已经推送过下线的会话（会话 ID → 首次推送时间）</summary>
    private readonly ConcurrentDictionary<string, DateTime> _kicked = new(StringComparer.Ordinal);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Options.SessionWatchdogEnabled)
        {
            Logger.LogInformation("界面会话巡检：已在配置里关闭（SessionWatchdogEnabled=false）");
            return;
        }

        var seconds = Options.SessionWatchdogSeconds <= 0 ? 15 : Options.SessionWatchdogSeconds;
        Logger.LogInformation("界面会话巡检：已启动，每 {Seconds} 秒检查一次本实例的在线连接", seconds);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // 巡检是后台兜底，任何异常都不能让循环退出
                Logger.LogWarning(ex, "界面会话巡检：本轮检查失败，等下一轮");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// 一轮巡检：本进程内每条连接都回 Redis 确认一次自己的界面会话还在不在。
    /// </summary>
    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        var connections = Registry.Snapshot();
        if (connections.Count == 0)
        {
            _kicked.Clear();
            return;
        }

        var stillConnected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var connection in connections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var sessionId = connection.SessionId;
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                continue;
            }

            stillConnected.Add(sessionId);
            if (_kicked.ContainsKey(sessionId))
            {
                // 这一轮已经推过，前端正在倒计时跳转，不重复打扰
                continue;
            }

            // 注意：这里必须用不刷新过期的 ExistsAsync。IDistributedCache 的 Get 会刷新滑动过期，
            // 巡检每 15 秒 Get 一次，等于给所有已弃用的会话无限续命，永远判不出「过期」。
            if (await Store.ExistsAsync(sessionId, cancellationToken))
            {
                // 会话还活着
                continue;
            }

            _kicked[sessionId] = DateTime.Now;
            Logger.LogInformation(
                "界面会话巡检：会话 {SessionId}（账号 {Account}，租户 {TenantId}）已过期或已失效，推送下线提示",
                sessionId,
                connection.Account,
                connection.TenantId);

            await Notifier.KickSessionAsync(sessionId, "登录已超时，请重新登录。");
        }

        // 会话已经不在本进程的连接里了（用户跳走了/断开了）：把标记清掉
        foreach (var key in _kicked.Keys)
        {
            if (!stillConnected.Contains(key))
            {
                _kicked.TryRemove(key, out _);
            }
        }
    }
}
