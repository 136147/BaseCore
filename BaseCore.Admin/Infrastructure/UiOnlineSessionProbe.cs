using BaseCore.DBCore.ViewModel;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面会话存活探测（<see cref="IUiOnlineSessionProbe"/> 的实现）。
    /// </summary>
    /// <remarks>
    /// 判定依据是界面自己的设备索引：登录成功时会把「设备 → 界面会话」写进 Redis
    /// （<see cref="UiSessionStore.BindDeviceAsync"/>，键 <c>UiDevice:{deviceId}</c>，TTL 与界面会话一致），
    /// 登出/被踢时会解绑。所以：
    /// <list type="number">
    /// <item>设备索引不存在 → 判不了（老数据、或索引过期了但会话可能还活着）→ 当未知，保留这一行；</item>
    /// <item>设备索引存在、但它指向的 <c>UiSession:{sid}</c> 已经过期 → 会话确实没了，按幽灵行处理；</item>
    /// <item>两个都在 → 会话活着，保留这一行。</item>
    /// </list>
    /// 注意：这里判断的是「界面会话」，不是框架的登录缓存（<c>LoginCacheService</c> 的 7 天键）——
    /// 界面会话才是用户在后台里待着的实际凭据，它过期时界面必须回登录页。
    /// </remarks>
    public sealed class UiOnlineSessionProbe(UiSessionStore Store) : IUiOnlineSessionProbe
    {
        /// <inheritdoc />
        public async Task<bool?> IsDeviceActiveAsync(string? deviceId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                // 老数据（设备标识列上线前写入的在线行）没有设备标识，无从判定：保留
                return null;
            }

            // 两个检查都必须「不刷新过期」：在线用户列表会被反复刷新，
            // 若这里走 Get（会续期滑动过期），幽灵行就永远判不掉。
            var sessionId = await Store.PeekDeviceSessionIdAsync(deviceId, cancellationToken);
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                // 索引不在：可能是索引过期/还没写过，也可能这台设备压根不是从界面登录的。
                // **判不了就当未知（返回 null，保留这一行）**——曾经这里直接返回 false，
                // 结果登录满 2 小时（索引先过期）的正常在线用户被置成 Offline，且再也不会回到 Online。
                return null;
            }

            return await Store.ExistsAsync(sessionId, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<DateTime?> GetSessionExpireAtAsync(string? deviceId, CancellationToken cancellationToken = default)
        {
            // 注意：SYS_ONLINE.SESSIONID 存的是令牌会话段（JWT 的 LoginSessionId），
            // 不是界面会话键 UiSession:{sid} 的那个 sid，两者不能混用（直接拼键会全部查不到）。
            // 真正的 sid 在设备索引 UiDevice:{deviceId} 的 data 字段里，这里沿着它取 TTL。
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return null;
            }

            var sessionId = await Store.PeekDeviceSessionIdAsync(deviceId, cancellationToken);
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return null;
            }

            // 界面会话的滑动过期时间就是「在线用户」里那一列真正的含义：
            // 空闲超过 SessionIdleMinutes（默认 120 分钟）没有接口调用/心跳，会话就没了。
            return await Store.GetExpireAtAsync(sessionId, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<bool> IsSessionActiveAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return false;
            }

            // 与设备索引判定一样：必须用不刷新的 Exists，否则列表一刷就把会话续命了。
            return await Store.ExistsAsync(sessionId, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<DateTime?> GetSessionExpireAtBySessionIdAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return null;
            }

            return await Store.GetExpireAtAsync(sessionId, cancellationToken);
        }
    }
}
