using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using SqlSugar;

namespace BaseCore;

/// <summary>
/// 「归属租户」的公共解析：把 <c>TenantId</c> 翻译成界面看得懂的名字，并给出平台页的下拉候选。
/// </summary>
/// <remarks>
/// 平台侧有一批页面本身就是跨租户的（定时任务、任务执行日志、消息模板/订阅/日志…），
/// 列表里只显示编码（<c>DEFAULT</c>、<c>PLATFORM</c>）根本分不清是哪家的数据。
/// 这些页面统一：<b>多一列「归属」+ 同名查询下拉</b>，显示名与候选都从这里取，不要再各写一份。
/// <para>
/// 查租户表一律用 <see cref="DbScope.ForPlatform{T}"/>：平台身份下全局租户过滤器本来就不生效，
/// 但显式摘掉才不会受登录身份影响（将来平台身份改成带租户上下文也不用改这里）。
/// 已删除的租户不返回；查不到名字时回落成编码本身——宁可显示编码，也不要让列空着。
/// </para>
/// </remarks>
public static class TenantScopeLabels
{
    /// <summary>平台内置数据在界面上的名字。</summary>
    public const string PlatformLabel = "平台";

    /// <summary>租户编码是否属于「平台」（空串与 PLATFORM 都算）。</summary>
    public static bool IsPlatform(string? tenantId)
        => string.IsNullOrWhiteSpace(tenantId)
           || string.Equals(tenantId.Trim(), BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 归属租户下拉：平台项固定排第一，后面是所有未删除的租户（按编码排序）。
    /// </summary>
    public static async Task<List<TenantOptionDto>> OptionsAsync(ISqlSugarClient db)
    {
        var tenants = await DbScope.ForPlatform(db.Queryable<SysTenant>())
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Code)
            .Select(x => new { x.Code, x.Name })
            .ToListAsync();

        var options = new List<TenantOptionDto>
        {
            new() { Code = BrandingScope.PlatformTenantCode, Name = PlatformLabel, IsPlatform = true }
        };
        options.AddRange(tenants
            .Where(x => !string.IsNullOrWhiteSpace(x.Code) && !IsPlatform(x.Code))
            .Select(x => new TenantOptionDto
            {
                Code = x.Code!,
                Name = string.IsNullOrWhiteSpace(x.Name) ? x.Code! : x.Name!,
                IsPlatform = false
            }));

        return options;
    }

    /// <summary>
    /// 把租户编码批量翻译成显示名：平台 → 「平台」，查不到租户 → 原编码（宁可显示编码，也不让列空着）。
    /// </summary>
    public static async Task<Dictionary<string, string>> NamesAsync(ISqlSugarClient db, IEnumerable<string?> tenantIds)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var wanted = tenantIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (wanted.Count == 0)
        {
            return names;
        }

        var tenants = await DbScope.ForPlatform(db.Queryable<SysTenant>())
            .Where(x => !x.IsDeleted && wanted.Contains(x.Code!))
            .Select(x => new { x.Code, x.Name })
            .ToListAsync();
        foreach (var tenant in tenants)
        {
            if (!string.IsNullOrWhiteSpace(tenant.Code))
            {
                names[tenant.Code!] = string.IsNullOrWhiteSpace(tenant.Name) ? tenant.Code! : tenant.Name!;
            }
        }

        foreach (var code in wanted)
        {
            if (!names.ContainsKey(code))
            {
                names[code] = IsPlatform(code) ? PlatformLabel : code;
            }
        }

        return names;
    }

    /// <summary>按显示名回填 DTO 的 <c>TenantName</c>（列表出参统一用这一份，不各页拼文案）。</summary>
    public static async Task FillAsync<T>(ISqlSugarClient db, IEnumerable<T> rows, Func<T, string?> tenantOf, Action<T, string> assign)
    {
        var list = rows as ICollection<T> ?? rows.ToList();
        if (list.Count == 0)
        {
            return;
        }

        var names = await NamesAsync(db, list.Select(tenantOf));
        foreach (var row in list)
        {
            var tenantId = tenantOf(row);
            if (!string.IsNullOrWhiteSpace(tenantId) && names.TryGetValue(tenantId.Trim(), out var name))
            {
                assign(row, name);
            }
        }
    }

    /// <summary>取显示名，拿不到就回落到编码本身。</summary>
    public static string Label(this Dictionary<string, string> names, string? tenantId)
        => string.IsNullOrWhiteSpace(tenantId)
            ? PlatformLabel
            : names.TryGetValue(tenantId.Trim(), out var label) ? label : tenantId.Trim();
}
