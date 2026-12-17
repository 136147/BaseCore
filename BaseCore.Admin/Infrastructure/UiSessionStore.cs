using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面会话存储：落在 Redis（宿主已注册 IDistributedCache），key 形如 <c>UiSession:{sid}</c>。
    /// </summary>
    /// <remarks>
    /// 第二个构造参数是宿主已单例注册的 Redis 连接，只用于<b>不刷新过期时间</b>的存在性检查
    /// （后台巡检与幽灵在线行判定用）。IDistributedCache 的 Redis 实现在 <c>Get</c> 时会刷新
    /// 滑动过期时间，巡检如果也走 <c>Get</c>，就会把已经没人用的会话一直续命，永远等不到「过期」。
    /// </remarks>
    public sealed class UiSessionStore(IDistributedCache Cache, IConnectionMultiplexer? Multiplexer = null)
    {
        /// <summary>会话 key 前缀</summary>
        public const string KeyPrefix = "UiSession:";

        /// <summary>默认空闲过期（分钟）；每次刷新令牌都会顺延</summary>
        public const int DefaultIdleMinutes = 120;

        /// <summary>IDistributedCache 的 Redis 实现把值存在 hash 的 data 字段</summary>
        private const string CacheDataField = "data";

        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        /// <summary>生成新的会话标识</summary>
        public static string CreateSessionId() => Guid.NewGuid().ToString("N");

        /// <summary>会话 Redis key</summary>
        public static string BuildKey(string sessionId) => KeyPrefix + sessionId;

        /// <summary>读取会话（不存在或已过期返回 null）</summary>
        public async Task<UiSession?> GetAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return null;
            }

            var json = await Cache.GetStringAsync(BuildKey(sessionId), cancellationToken);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<UiSession>(json, JsonOptions);
            }
            catch (JsonException)
            {
                // 结构变更导致旧会话反序列化失败：当作已失效，让用户重新登录
                await RemoveAsync(sessionId, cancellationToken);
                return null;
            }
        }

        /// <summary>
        /// 只续期、不读内容（页面心跳用）：把会话的滑动过期时间往后推。
        /// </summary>
        /// <remarks>
        /// 「页面一直开着、但用户只是在看/滚动，没有触发任何接口调用」时，<see cref="GetAsync"/> 不会被调到，
        /// 会话就会按空闲时间过期，用户下一次点击才发现掉了。页面通过已有的 SignalR 连接发心跳，
        /// 这里把 TTL 推到 <paramref name="idleMinutes"/>，等价于「人还在用」。真正的空闲超时仍然有效：
        /// 标签页隐藏或 5 分钟没交互，前端就不发心跳了。
        /// </remarks>
        public async Task<bool> TouchAsync(string? sessionId, int idleMinutes = DefaultIdleMinutes, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return false;
            }

            var key = BuildKey(sessionId);
            var ttl = TimeSpan.FromMinutes(idleMinutes <= 0 ? DefaultIdleMinutes : idleMinutes);

            if (Multiplexer is null)
            {
                // 没拿到原生连接：退回 GetStringAsync（IDistributedCache 的读取本身会刷新滑动过期）
                return !string.IsNullOrWhiteSpace(await Cache.GetStringAsync(key, cancellationToken));
            }

            var db = Multiplexer.GetDatabase();

            // 走原生连接的那几处不走 IDistributedCache，拿不到注册时的 InstanceName 前缀，
            // 所以这里显式加应用前缀（AppKeyScope），否则会和缓存路径读写到两个不同的键。
            var rawKey = AppKeyScope.Scope(key);
            if (!await db.KeyExistsAsync(rawKey))
            {
                return false;
            }

            await db.KeyExpireAsync(rawKey, ttl);
            return true;
        }

        /// <summary>写入/续期会话</summary>
        /// <remarks>
        /// 过期策略是<b>滑动</b>（空闲 120 分钟才过期），不是绝对过期：
        /// 绝对过期会让「一直在用」的用户在登录满 2 小时后被硬踢下线，
        /// 而滑动过期才是运维语义上的「空闲超时」——活跃用户不断续期，闲置才失效。
        /// Redis 的 IDistributedCache 实现会在每次 Get 时刷新滑动过期时间，
        /// 所以界面只要在读会话（每次请求都会读），就自动续期。
        /// 配对的后台巡检（<see cref="UiSessionWatchdog"/>）负责把「真的过期了」的页面推回登录页。
        /// </remarks>
        public async Task SaveAsync(string sessionId, UiSession session, CancellationToken cancellationToken = default)
        {
            var json = JsonSerializer.Serialize(session, JsonOptions);
            await Cache.SetStringAsync(BuildKey(sessionId), json, new DistributedCacheEntryOptions
            {
                SlidingExpiration = TimeSpan.FromMinutes(DefaultIdleMinutes)
            }, cancellationToken);
        }

        /// <summary>
        /// 会话是否还存在（<b>不刷新</b>滑动过期）。
        /// </summary>
        /// <remarks>
        /// 后台巡检专用：走原生 Redis 连接做 <c>EXISTS</c>，不会像 <see cref="GetAsync"/> 那样
        /// 顺带把滑动过期时间往后推。没有接到 Redis 连接时（内存缓存/单机演示）退化成读一次，
        /// 语义上仍然正确，只是会刷新一次过期时间。
        /// </remarks>
        public async Task<bool> ExistsAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return false;
            }

            if (Multiplexer is null)
            {
                return !string.IsNullOrWhiteSpace(await Cache.GetStringAsync(BuildKey(sessionId), cancellationToken));
            }

            return await Multiplexer.GetDatabase().KeyExistsAsync(AppKeyScope.Scope(BuildKey(sessionId)));
        }

        /// <summary>
        /// 读界面会话的到期时间（不续期）。
        /// </summary>
        /// <remarks>
        /// 会话是滑动过期的（每次接口调用/心跳都会把 TTL 顶回去），所以这里把剩余 TTL 换算成绝对时间。
        /// 只在「在线用户」这类只读展示里用，别在需要保活的路径上调它。
        /// </remarks>
        public async Task<DateTime?> GetExpireAtAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || Multiplexer is null)
            {
                return null;
            }

            var ttl = await Multiplexer.GetDatabase().KeyTimeToLiveAsync(AppKeyScope.Scope(BuildKey(sessionId)));
            return ttl is null || ttl.Value <= TimeSpan.Zero ? null : DateTime.Now.Add(ttl.Value);
        }

        /// <summary>删除会话（登出 / 令牌彻底失效）</summary>
        public async Task RemoveAsync(string? sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return;
            }

            await Cache.RemoveAsync(BuildKey(sessionId), cancellationToken);
        }

        /// <summary>设备索引 key 前缀：一台设备一个 key，值为该设备当前有效的会话 ID</summary>
        public const string DeviceKeyPrefix = "UiDevice:";

        /// <summary>
        /// 设备索引的保留天数：只是「这台设备最近登录过」的记忆窗口，不是会话寿命
        /// </summary>
        private const int DeviceIndexDays = 7;

        /// <summary>设备索引 Redis key</summary>
        public static string BuildDeviceKey(string deviceId) => DeviceKeyPrefix + deviceId;

        /// <summary>读取设备当前绑定的会话 ID（没有则返回 null）</summary>
        public async Task<string?> GetDeviceSessionIdAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return null;
            }

            var sessionId = await Cache.GetStringAsync(BuildDeviceKey(deviceId), cancellationToken);
            return string.IsNullOrWhiteSpace(sessionId) ? null : sessionId;
        }

        /// <summary>
        /// 读取设备当前绑定的会话 ID，<b>不刷新</b>滑动过期（幽灵在线行探测用）。
        /// </summary>
        /// <remarks>
        /// 直接用原生 Redis 从缓存条目的 hash <c>data</c> 字段取值：<c>GetStringAsync</c> 会刷新滑动过期，
        /// 在线用户列表每刷一次就给这些会话续一次命，那些「浏览器早关了」的在线行就永远判不掉。
        /// </remarks>
        public async Task<string?> PeekDeviceSessionIdAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return null;
            }

            if (Multiplexer is null)
            {
                return await GetDeviceSessionIdAsync(deviceId, cancellationToken);
            }

            var value = await Multiplexer.GetDatabase().HashGetAsync(AppKeyScope.Scope(BuildDeviceKey(deviceId)), CacheDataField);
            return value.IsNullOrEmpty ? null : value.ToString();
        }

        /// <summary>把设备绑定到当前会话（同设备再次登录会覆盖为最新会话）</summary>
        public async Task BindDeviceAsync(string deviceId, string sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(sessionId))
            {
                return;
            }

            await Cache.SetStringAsync(BuildDeviceKey(deviceId), sessionId, new DistributedCacheEntryOptions
            {
                // 设备索引不能跟会话一样「滑动 2 小时就过期」：它只在登录那一刻被写一次，
                // 之后没有代码读它来续期（在线用户列表用的是不刷新的 PeekDeviceSessionIdAsync），
                // 于是登录满 2 小时后索引自己消失、会话却还活着 —— 在线用户列表就把这条正常在线的行
                // 判成幽灵行、置成 Offline，而且再也不会自己回到 Online，整页看上去「没有数据」。
                // 所以改用较长的绝对过期：索引只表达「这台设备最近登录过」，
                // 真正的存活与否由它指向的 UiSession 还在不在决定。
                AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(DeviceIndexDays)
            }, cancellationToken);
        }

        /// <summary>
        /// 解绑设备（登出时用）。带 sessionId 时只在「设备仍指向该会话」时解绑，
        /// 避免旧标签页登出时把同设备其它标签页刚建立的新绑定误删。
        /// </summary>
        public async Task UnbindDeviceAsync(string? deviceId, string? sessionId = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                var current = await GetDeviceSessionIdAsync(deviceId, cancellationToken);
                if (!string.Equals(current, sessionId, StringComparison.Ordinal))
                {
                    return;
                }
            }

            await Cache.RemoveAsync(BuildDeviceKey(deviceId), cancellationToken);
        }
    }
}
