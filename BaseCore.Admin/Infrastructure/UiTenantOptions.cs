namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 平台页「归属租户」列 / 下拉的共享实现（消息中心三页 + 定时任务 + 任务执行日志…）。
/// </summary>
/// <remarks>
/// 平台管理里有一批页面本身就是跨租户的：同一张列表里既有平台内置数据、又有各租户的数据，
/// 只显示 <c>TenantId</c> 编码根本分不清是谁的。这些页面统一：<b>多一列「归属」+ 同名查询下拉</b>，
/// 显示名与候选都从这里取，不要再各写一份。
/// <para>
/// 约定：
/// – 列名固定 <c>tenantId</c>（实体真实列，网格的查询行才认它）；
/// – 显示走 <c>CellTemplates["tenantId"]</c>，用 <see cref="TenantOptions.Label"/>（接口回的 tenantName 优先）；
/// – 筛选走 <c>FilterOptionSources["tenantId"]</c>，候选来自 <see cref="LoadAsync"/>；
/// – 服务端列表必须回填 <c>TenantName</c>（<c>TenantScopeLabels.NamesAsync</c>）；
/// – 只有 <c>/admin/plat/**</c> 页面加这一列，租户页不加（租户只会看到自己的数据）。
/// </para>
/// </remarks>
public static class UiTenantOptions
{
    /// <summary>平台内置数据在界面上的名字。</summary>
    public const string PlatformLabel = "平台";

    /// <summary>归属列名：必须是实体真实列，网格的查询行才认它（派生列会被服务端拒掉）。</summary>
    public const string Column = "tenantId";

    /// <summary>消息中心三页的默认候选接口（模板 / 订阅 / 发送日志共用）。</summary>
    public const string MessageEndpoint = "/api/UiMessageTemplate/Tenants";

    /// <summary>平台页判定与后台区域守卫同一口径：路由以 /admin/plat 开头。</summary>
    public static bool IsPlatformPage(NavigationManager navigation)
        => navigation.Uri.Contains("/admin/plat/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 拉归属候选（平台项 + 所有租户）。接口失败时返回空集合：
    /// 列表照常显示租户编码，只是没有下拉，不影响页面本身。
    /// </summary>
    /// <param name="api">界面接口客户端</param>
    /// <param name="endpoint">候选接口（平台各控制器自己的 <c>Tenants</c> 动作），默认消息中心那条</param>
    public static async Task<TenantOptions> LoadAsync(UiApiClient api, string? endpoint = null)
    {
        var url = string.IsNullOrWhiteSpace(endpoint) ? MessageEndpoint : endpoint!;
        var result = await api.PostAsync<List<TenantOptionDto>>(url, new { });
        if (!result.Succeeded || result.Data is not { Count: > 0 })
        {
            return TenantOptions.Empty;
        }

        var choices = result.Data
            .Where(x => !string.IsNullOrWhiteSpace(x.Code))
            .GroupBy(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new KeyValuePair<string, string>(
                g.Key,
                string.IsNullOrWhiteSpace(g.First().Name) ? g.Key : g.First().Name!))
            .ToList();

        return new TenantOptions(
            choices,
            new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase)
            {
                [Column] = choices
            });
    }
}

/// <summary>「归属」列的下拉候选与显示名映射（平台页共享）。</summary>
public sealed class TenantOptions
{
    /// <summary>没有候选时用的空实例（界面回落成显示编码）。</summary>
    public static TenantOptions Empty { get; } = new([], new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>());

    private readonly Dictionary<string, string> _names;

    public TenantOptions(
        IReadOnlyList<KeyValuePair<string, string>> choices,
        IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> filters)
    {
        Choices = choices;
        Filters = filters;
        _names = choices.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>查询行下拉候选与 EntityCrud 的 FilterOptionSources 结构一致（键 = 归属列名）。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> Filters { get; }

    /// <summary>下拉候选（显示名 → 租户编码），供表单里的归属下拉使用。</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Choices { get; }

    /// <summary>
    /// 归属列文案：接口回填的 tenantName 优先，其次本地「编码 → 名称」，最后回落编码；
    /// 空编码与 PLATFORM 都显示「平台」。
    /// </summary>
    public string Label(string? tenantName, string? tenantId)
    {
        if (!string.IsNullOrWhiteSpace(tenantName))
        {
            return tenantName.Trim();
        }

        var code = tenantId?.Trim();
        if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "PLATFORM", StringComparison.OrdinalIgnoreCase))
        {
            return UiTenantOptions.PlatformLabel;
        }

        return _names.TryGetValue(code, out var name) ? name : code;
    }
}
