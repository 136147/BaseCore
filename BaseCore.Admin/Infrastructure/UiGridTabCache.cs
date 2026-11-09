using System.Text.Json;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 一次网格查询的完整现场：行数据 + 查询条件 + 分页/排序。
/// </summary>
/// <remarks>
/// 和 sessionStorage 里的快照唯一的区别是「多了行数据」，因为它的用途就是让切回页签时
/// 既不重新请求列表接口、也不把查询控件里的已填值清空。
/// </remarks>
public sealed class UiGridTabState
{
    /// <summary>当前页码</summary>
    public int PageIndex { get; set; } = 1;

    /// <summary>用户选的每页条数（null = 用页面默认）</summary>
    public int? PageSize { get; set; }

    /// <summary>模糊查询关键字</summary>
    public string? Keyword { get; set; }

    /// <summary>排序列</summary>
    public string? SortField { get; set; }

    /// <summary>排序是否倒序</summary>
    public bool SortDesc { get; set; }

    /// <summary>快捷查询条里的下拉条件（枚举/字典列）</summary>
    public Dictionary<string, string>? EnumFilters { get; set; }

    /// <summary>表头查询行 / 快捷查询条里的文本、数字、单日期条件</summary>
    public Dictionary<string, string>? ColumnFilters { get; set; }

    /// <summary>日期范围条件的结束日期</summary>
    public Dictionary<string, string>? ColumnFilterTo { get; set; }

    /// <summary>创建时间起</summary>
    public string? CreatedFrom { get; set; }

    /// <summary>创建时间止</summary>
    public string? CreatedTo { get; set; }

    /// <summary>总条数</summary>
    public int TotalCount { get; set; }

    /// <summary>总页数</summary>
    public int TotalPages { get; set; }

    /// <summary>当前页的行数据</summary>
    public List<Dictionary<string, JsonElement>> Rows { get; set; } = new();
}

/// <summary>
/// 网格现场缓存：按 Blazor 电路（= 一个浏览器页签里的一次会话）保存每个页面最近一次查询的结果。
/// </summary>
/// <remarks>
/// 为什么要有它：
/// 切页签在 Blazor 里不是「隐藏」页面，而是把旧页面组件整个拆掉、按新路由再建一个——组件字段全没了。
/// 旧实现只靠 sessionStorage 里的一份「查询条件快照」恢复关键字和枚举筛选，于是出现两个问题：
/// 1. 控件里的值（表头查询行、快捷查询条的文本/日期，存放在 <c>_columnFilters</c>/<c>_columnFilterTo</c>）
///    根本不在快照里，切回来就是空的；
/// 2. 行缓存按「查询条件指纹」比对，指纹里含上面那些没恢复的条件，于是永远对不上 →
///    菜单上「切换时刷新界面」明明没勾，切回来还是重新请求一次列表接口。
/// 这里把行和条件一起按电路存起来，切回来整份还原，既不发请求、也不会清空控件。
/// 生命周期跟着电路走：关闭浏览器页签 / 会话失效（Scoped 被释放）自动消失，不落库、不串号。
/// </remarks>
public sealed class UiGridTabCache
{
    /// <summary>最多保留多少个页面现场（电路存活期间访问过的页面数量有限，这里只是兜底）</summary>
    private const int MaxEntries = 200;

    /// <summary>现场键的公共前缀，与 <c>EntityCrud.BuildQueryStateKey()</c> 保持一致（按路由批量清理时要拼前缀）</summary>
    private const string KeyPrefix = "bc:grid-state:";

    private readonly Dictionary<string, UiGridTabState> _states = new(StringComparer.Ordinal);

    /// <summary>取某个页面的现场</summary>
    public bool TryGet(string key, out UiGridTabState state)
    {
        if (_states.TryGetValue(key, out var found))
        {
            state = found;
            return true;
        }

        state = null!;
        return false;
    }

    /// <summary>记录某个页面的现场</summary>
    public void Set(string key, UiGridTabState state)
    {
        if (_states.Count >= MaxEntries && !_states.ContainsKey(key))
        {
            _states.Clear();
        }

        _states[key] = state;
    }

    /// <summary>丢掉某个页面的现场（菜单勾了「切换时刷新界面」时用）</summary>
    public void Remove(string key) => _states.Remove(key);

    /// <summary>
    /// 丢掉某个路由下所有页面的现场（页签被关掉时用）。
    /// </summary>
    /// <remarks>
    /// 键形如 <c>bc:grid-state:{路由}|{控制器}|{列表动作}|{固定过滤}</c>，所以按「前缀 + 路由 + 竖线」匹配；
    /// 用户关掉页签就说明这个页面不必再保留现场——下次打开应该是空查询框 + 重新查一次。
    /// 路由会有 /admin 前缀与菜单相对路径两种写法，两种都试。
    /// </remarks>
    /// <returns>清掉的现场个数</returns>
    public int RemoveByRoute(string? route)
    {
        var normalized = NormalizeRoute(route);
        if (normalized.Length == 0)
        {
            return 0;
        }

        var prefixes = new List<string> { KeyPrefix + normalized + "|" };
        if (normalized.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase))
        {
            prefixes.Add(KeyPrefix + normalized[6..] + "|");
        }
        else if (normalized.StartsWith('/'))
        {
            prefixes.Add(KeyPrefix + "/admin" + normalized + "|");
        }

        var keys = _states.Keys
            .Where(key => prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        foreach (var key in keys)
        {
            _states.Remove(key);
        }

        return keys.Count;
    }

    private static string NormalizeRoute(string? route)
    {
        var trimmed = (route ?? string.Empty).Trim();
        if (trimmed.Length > 1)
        {
            trimmed = trimmed.TrimEnd('/');
        }

        return trimmed;
    }
}
