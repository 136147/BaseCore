namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面品牌（名称 / Logo / 页脚 / 主色）读取器
    /// </summary>
    /// <remarks>
    /// 品牌来自 <c>POST /api/Ui/Profile</c>（数据库 PLAT_CONFIG 里的 ui.* 优先，没有才用 appsettings 的 Ui 段）。
    /// 外壳、登录页都要它，所以做成 Scoped 缓存：一次作用域内只请求一次接口。
    /// 平台配置页保存品牌后调用 <see cref="Invalidate"/>，下一次渲染就会重新拉取。
    /// </remarks>
    public sealed class UiBrandProvider(UiApiClient Api)
    {
        private UiProfileOut? _cached;

        /// <summary>已缓存的品牌（未加载过为 null）</summary>
        public UiProfileOut? Current => _cached;

        /// <summary>界面名称（未加载时给一个中性默认值，避免闪烁成空白）</summary>
        public string Title => string.IsNullOrWhiteSpace(_cached?.Title) ? "管理后台" : _cached!.Title;

        /// <summary>页脚文字</summary>
        public string? Footer => _cached?.Footer;

        /// <summary>
        /// 取品牌信息：命中缓存直接返回；登录页是匿名页，接口本身允许匿名访问。
        /// </summary>
        public async Task<UiProfileOut?> GetAsync()
        {
            if (_cached is not null)
            {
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
                }
            }
            catch (Exception)
            {
                // 取不到品牌不影响界面可用性，外壳按默认名称渲染
            }

            return _cached;
        }

        /// <summary>丢弃缓存（保存品牌后调用）</summary>
        public void Invalidate() => _cached = null;

        /// <summary>品牌变化通知：外壳与登录页订阅它，保存后立刻重渲染，不必等整页刷新</summary>
        public event Action? Changed;

        /// <summary>广播“品牌已变化”（调用前请先 <see cref="Invalidate"/> 并重新 <see cref="GetAsync"/>）</summary>
        public void NotifyChanged() => Changed?.Invoke();
    }
}
