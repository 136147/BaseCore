using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表执行上下文工厂：把当前请求身份翻译成 <see cref="ReportQueryContext"/>
/// </summary>
/// <remarks>
/// 跨租户开关只在这里收口：普通接口无论前端传什么 <c>TenantIds</c> 都不会生效；
/// 跨租户接口必须由平台身份 + 单独的权限码（控制器上登记）放进来。
/// </remarks>
internal static class ReportRunContextFactory
{
    /// <summary>
    /// 创建「指定租户」的执行上下文：只有匿名分享链接用得上（<c>/s/{token}</c> 不带登录态，
    /// 没有租户 claim，必须由分享记录显式给出归属租户，否则数据集 SQL 里的 <c>@tenantId</c> 是空串）。
    /// </summary>
    /// <param name="tenantId">分享记录上的归属租户</param>
    public static ReportQueryContext CreateForTenant(string? tenantId)
    {
        return new ReportQueryContext
        {
            TenantId = (tenantId ?? string.Empty).Trim(),
            IsPlatform = false,
            AllowCrossTenant = false,
            TenantIds = [],
            UserId = 0,
            Account = "share",
            Now = DateTime.Now
        };
    }

    /// <summary>
    /// 创建执行上下文
    /// </summary>
    /// <param name="allowCrossTenant">调用入口是否声明为跨租户入口</param>
    /// <param name="tenantIds">调用方指定的租户范围（仅跨租户入口使用）</param>
    public static ReportQueryContext Create(bool allowCrossTenant = false, IEnumerable<string>? tenantIds = null)
    {
        var platform = HttpContextHelper.IsPlatformUser;
        var tenantId = HttpContextHelper.DataTenantId;

        return new ReportQueryContext
        {
            TenantId = string.IsNullOrWhiteSpace(tenantId) ? HttpContextHelper.TenantId : tenantId,
            IsPlatform = platform,
            AllowCrossTenant = allowCrossTenant && platform,
            TenantIds = (tenantIds ?? [])
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UserId = HttpContextHelper.UserId,
            Account = App.User?.Identity?.Name ?? string.Empty,
            Now = DateTime.Now
        };
    }
}
