using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 消息中心的「归属租户」工具：平台页要能区分一条数据是平台内置的还是哪个租户的，
/// 三个平台页（消息模板 / 消息订阅 / 发送日志）共用同一套编码 → 显示名映射。
/// </summary>
/// <remarks>
/// 真正的实现在 <see cref="TenantScopeLabels"/>（DBCore 公共能力，定时任务等其它跨租户平台页也用它）；
/// 这里只保留消息中心内部的短名，避免各服务到处引用 DBCore 的静态类。
/// </remarks>
internal static class MessageTenantScope
{
    /// <summary>平台内置数据在界面上的名字。</summary>
    public const string PlatformLabel = TenantScopeLabels.PlatformLabel;

    /// <summary>租户编码是否属于「平台」（空串与 PLATFORM 都算）。</summary>
    public static bool IsPlatform(string? tenantId) => TenantScopeLabels.IsPlatform(tenantId);

    /// <summary>归属租户下拉：平台项固定排第一，后面是所有未删除的租户（按编码排序）。</summary>
    public static Task<List<TenantOptionDto>> OptionsAsync(ISqlSugarClient db) => TenantScopeLabels.OptionsAsync(db);

    /// <summary>把租户编码批量翻译成显示名：平台 → 「平台」，查不到租户 → 原编码。</summary>
    public static Task<Dictionary<string, string>> NamesAsync(ISqlSugarClient db, IEnumerable<string?> tenantIds)
        => TenantScopeLabels.NamesAsync(db, tenantIds);

    /// <summary>取显示名，拿不到就回落到编码本身。</summary>
    public static string Label(this Dictionary<string, string> names, string? tenantId)
    {
        if (!string.IsNullOrWhiteSpace(tenantId) && names.TryGetValue(tenantId.Trim(), out var label))
        {
            return label;
        }

        return TenantScopeLabels.IsPlatform(tenantId)
            ? TenantScopeLabels.PlatformLabel
            : tenantId?.Trim() ?? TenantScopeLabels.PlatformLabel;
    }
}
