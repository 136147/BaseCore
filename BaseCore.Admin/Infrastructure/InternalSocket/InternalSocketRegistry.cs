using System.Collections.Concurrent;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 内部 Socket 连接登记表（进程内单例）。
/// 这里只记“谁连着”，不存业务数据：单点登录要按 租户 + 用户 找到旧连接并把它踢掉。
/// 多实例部署时应换成 Redis 广播，当前按单实例演示宿主设计，接 Redis 的位置就是本类。
/// </summary>
public sealed class InternalSocketRegistry
{
    private readonly ConcurrentDictionary<string, ConnectionInfo> _connections = new(StringComparer.Ordinal);

    /// <summary>新增连接。</summary>
    public void Add(ConnectionInfo info) => _connections[info.ConnectionId] = info;

    /// <summary>移除连接。</summary>
    public void Remove(string? connectionId)
    {
        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            _connections.TryRemove(connectionId, out _);
        }
    }

    /// <summary>记录一次页面心跳（SignalR <c>Ping</c>）：只更新最后活跃时间，不影响登记内容。</summary>
    public void Touch(string? connectionId)
    {
        if (!string.IsNullOrWhiteSpace(connectionId)
            && _connections.TryGetValue(connectionId!, out var info))
        {
            info.Touch();
        }
    }

    /// <summary>某个用户的全部连接（用于踢下线）。</summary>
    public IReadOnlyList<ConnectionInfo> ConnectionsOf(string tenantId, decimal userId) =>
        _connections.Values
            .Where(x => string.Equals(x.TenantId, tenantId, StringComparison.OrdinalIgnoreCase) && x.UserId == userId)
            .ToList();

    /// <summary>某个界面会话的全部连接（设备级单账号：按会话踢掉同设备上旧账户的界面）。</summary>
    public IReadOnlyList<ConnectionInfo> ConnectionsOfSession(string sessionId) =>
        string.IsNullOrWhiteSpace(sessionId)
            ? Array.Empty<ConnectionInfo>()
            : _connections.Values
                .Where(x => string.Equals(x.SessionId, sessionId, StringComparison.Ordinal))
                .ToList();

    /// <summary>当前在线连接数（自检与排查用）。</summary>
    public int Count => _connections.Count;

    /// <summary>
    /// 本进程全部连接的快照（后台巡检用：逐条确认它背后的界面会话是否还活着）。
    /// </summary>
    public IReadOnlyList<ConnectionInfo> Snapshot() => _connections.Values.ToList();

    /// <summary>连接信息快照。</summary>
    public sealed class ConnectionInfo
    {
        private long _lastActiveTicks = DateTime.Now.Ticks;

        public string ConnectionId { get; init; } = string.Empty;
        public decimal UserId { get; init; }
        public string TenantId { get; init; } = string.Empty;
        public string Account { get; init; } = string.Empty;
        public string SessionId { get; init; } = string.Empty;
        public DateTime ConnectedAt { get; init; } = DateTime.Now;

        /// <summary>最后一次收到该连接「页面心跳」（SignalR <c>Ping</c>）的时间</summary>
        public DateTime LastActiveAt => new(Interlocked.Read(ref _lastActiveTicks), DateTimeKind.Local);

        /// <summary>记录一次心跳（并发安全，巡检线程随时在读）</summary>
        public void Touch() => Interlocked.Exchange(ref _lastActiveTicks, DateTime.Now.Ticks);

        /// <summary>最近 <paramref name="window"/> 内有没有心跳：用来区分「页面开着在用」和「页面挂着没人管」</summary>
        public bool IsActiveWithin(TimeSpan window) => DateTime.Now - LastActiveAt <= window;
    }
}
