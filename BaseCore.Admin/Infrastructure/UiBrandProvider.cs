namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面品牌（名称 / Logo / 页脚 / 主色）读取器
    /// </summary>
    /// <remarks>
    /// 品牌来自 <c>POST /api/Ui/Profile</c>（数据库 PLAT_CONFIG 里的 ui.* 优先，没有才用 appsettings 的 Ui 段）。
    /// 外壳、登录页都要它，所以做成 Scoped 缓存：一次作用域内只请求一次接口。
    /// 平台配置页保存品牌后调用 <see cref="Invalidate"/>，下一次渲染就会重新拉取。
    /// <para>
    /// 另外还有一份 <b>进程级</b> 缓存（下面的 <c>Shared</c>）：预渲染与交互式电路是两个 DI 作用域，
    /// 只靠 Scoped 缓存的话，电路里的第一帧必然拿不到品牌，于是标题从配置值变回「管理后台」、
    /// 主色变回默认蓝、页脚整行消失（卡片高度跟着变、垂直居中又把它挪一次），
    /// 等接口回来再变回去 —— 用户看到的就是「刷新时界面闪两下」（2026-11-24 用户报的登录页闪动）。
    /// 预渲染阶段拉到的结果放进进程级缓存，电路第一帧就能<b>同步</b>命中，
    /// 首帧与预渲染的 HTML 完全一致，不再有中间态。
    /// </para>
    /// </remarks>
    public sealed class UiBrandProvider(UiApiClient Api)
    {
        /// <summary>进程级缓存的一项：品牌数据 + 过期时间</summary>
        private sealed record SharedEntry(UiProfileOut Profile, DateTime ExpiresAtUtc);

        /// <summary>进程级缓存：键是租户编码（空串 = 平台/未指定租户）。预渲染写入、电路读取，跨作用域共享。</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SharedEntry> Shared = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>进程级缓存的存活时间：品牌改动不频繁，但也不能让别的节点改了之后长时间不生效</summary>
        private static readonly TimeSpan SharedLifetime = TimeSpan.FromMinutes(2);

        private UiProfileOut? _cached;

        private static string SharedKey(string? tenantCode)
            => string.IsNullOrWhiteSpace(tenantCode) ? string.Empty : tenantCode.Trim();

        /// <summary>从进程级缓存取（过期或没有就返回 false）</summary>
        private static bool TryGetShared(string key, out UiProfileOut? profile)
        {
            profile = null;
            if (!Shared.TryGetValue(key, out var entry))
            {
                return false;
            }

            if (entry.ExpiresAtUtc <= DateTime.UtcNow)
            {
                Shared.TryRemove(key, out _);
                return false;
            }

            profile = entry.Profile;
            return true;
        }

        private static void SetShared(string key, UiProfileOut profile)
        {
            // 键的基数很小（平台 + 各租户），顺手清掉过期项，防止长期运行积累
            if (Shared.Count > 32)
            {
                var now = DateTime.UtcNow;
                foreach (var pair in Shared)
                {
                    if (pair.Value.ExpiresAtUtc <= now)
                    {
                        Shared.TryRemove(pair.Key, out _);
                    }
                }
            }

            Shared[key] = new SharedEntry(profile, DateTime.UtcNow + SharedLifetime);
        }

        /// <summary>已缓存的品牌（未加载过为 null）</summary>
        public UiProfileOut? Current => _cached;

        /// <summary>
        /// 同步取一份「已经拿到的」品牌（实例缓存优先，其次进程级缓存），没有就返回 null。
        /// </summary>
        /// <remarks>
        /// 给页面在**渲染期**先把值填进输入框用：外壳（MainLayout）加载品牌要 await，页面组件的
        /// <c>OnInitialized</c> 可能在那之前就跑完了，于是输入框先渲染成空、等接口回来才填上，
        /// 看着就是「打开/切换过来时数据延迟出来」。渲染期同步 Peek 一次即可让首帧就是真实值。
        /// 平台页优先取平台键（<c>""</c> 与 <c>PLATFORM</c> 两种写法都试）。
        /// </remarks>
        public UiProfileOut? Peek()
        {
            if (_cached is not null)
            {
                return _cached;
            }

            if (TryGetShared(string.Empty, out var platform) && platform is not null)
            {
                return platform;
            }

            return TryGetShared("PLATFORM", out var platTenant) ? platTenant : null;
        }

        /// <summary>界面名称（未加载时给一个中性默认值，避免闪烁成空白）</summary>
        public string Title => string.IsNullOrWhiteSpace(_cached?.Title) ? "管理后台" : _cached!.Title;

        /// <summary>页脚文字</summary>
        public string? Footer => _cached?.Footer;

        /// <summary>
        /// 取品牌信息：命中缓存直接返回；登录页是匿名页，接口本身允许匿名访问。
        /// 进程级缓存命中时这里是**同步**完成的（不产生中间帧）。
        /// </summary>
        public async Task<UiProfileOut?> GetAsync()
        {
            if (_cached is not null)
            {
                return _cached;
            }

            if (TryGetShared(SharedKey(null), out var shared))
            {
                _cached = shared;
                return _cached;
            }

            return await LoadAsync(null);
        }

        /// <summary>
        /// 按租户编码取品牌（登录页租户下拉切换时用）：
        /// 该租户配过“租户配置”就返回租户品牌，否则接口自动回落到平台配置。
        /// </summary>
        /// <param name="tenantCode">租户编码，空值等价于 <see cref="GetAsync"/></param>
        public async Task<UiProfileOut?> GetForTenantAsync(string? tenantCode)
        {
            var normalized = string.IsNullOrWhiteSpace(tenantCode) ? null : tenantCode.Trim();

            // 缓存命中要求“同一租户”：登录页从“某租户”切回“平台/不选租户”时必须重新拉
            if (_cached is not null)
            {
                var cachedTenant = _cached.FromTenant ? _cached.TenantCode : null;
                if (cachedTenant == normalized)
                {
                    return _cached;
                }
            }

            if (TryGetShared(SharedKey(normalized), out var shared))
            {
                var sharedTenant = shared!.FromTenant ? shared.TenantCode : null;
                if (sharedTenant == normalized)
                {
                    _cached = shared;
                    return _cached;
                }
            }

            return await LoadAsync(normalized);
        }

        private async Task<UiProfileOut?> LoadAsync(string? tenantCode)
        {
            try
            {
                var body = new Dictionary<string, object?>();
                if (!string.IsNullOrWhiteSpace(tenantCode))
                {
                    body["tenantId"] = tenantCode;
                }

                var result = await Api.PostAnonymousAsync<UiProfileOut>("/api/Ui/Profile", body);
                if (result.Succeeded && result.Data is not null)
                {
                    _cached = result.Data;
                    SetShared(SharedKey(tenantCode), result.Data);
                }
            }
            catch (Exception)
            {
                // 取不到品牌不影响界面可用性，外壳按默认名称渲染
            }

            return _cached;
        }

        /// <summary>丢弃缓存（保存品牌后调用）：Scoped 与进程级一起清，别的节点改了也能靠 2 分钟 TTL 兜底</summary>
        public void Invalidate()
        {
            _cached = null;
            Shared.Clear();
        }

        /// <summary>品牌变化通知：外壳与登录页订阅它，保存后立刻重渲染，不必等整页刷新</summary>
        public event Action? Changed;

        /// <summary>广播“品牌已变化”（调用前请先 <see cref="Invalidate"/> 并重新 <see cref="GetAsync"/>）</summary>
        public void NotifyChanged() => Changed?.Invoke();
    }
}
