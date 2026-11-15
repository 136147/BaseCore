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

    /// <summary>
    /// 用户选中的行主键（null = 没选）。
    /// </summary>
    /// <remarks>
    /// 必须跟着现场一起存：切页签回来是「整份还原行 + 条件」，不经过 LoadAsync，
    /// 也就不会走那边「自动选中第一行」的分支。少了它，主子表切回来会变成
    /// 「主表没有高亮行 → 子表拿不到父键 → 下半部分空白」，这正是用户报的问题。
    /// </remarks>
    public string? SelectedRowKey { get; set; }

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

    /// <summary>
    /// 「左树右列表」这类面板的选中态键前缀（树选中哪个节点不是网格现场，但同样要跟着页签走）。
    /// </summary>
    private const string ViewStatePrefix = "bc:view-state:";

    private readonly Dictionary<string, UiGridTabState> _states = new(StringComparer.Ordinal);

    /// <summary>面板级选中态：键 → 值（目前是树节点主键，空串表示「顶级」）</summary>
    private readonly Dictionary<string, string> _viewStates = new(StringComparer.Ordinal);

    /// <summary>
    /// 记录一块面板的选中态（左树的选中节点等）。
    /// </summary>
    /// <remarks>
    /// 为什么不用 <see cref="UiGridTabState"/>：树面板本身不查网格，没有行和查询条件，
    /// 塞进网格现场会凭空造出一份「空行现场」，切回来时把右侧列表刷成空表。
    /// </remarks>
    public void SetViewState(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(key) || value is null)
        {
            _viewStates.Remove(key);
            return;
        }

        if (_viewStates.Count >= MaxEntries && !_viewStates.ContainsKey(key))
        {
            _viewStates.Clear();
        }

        _viewStates[key] = value;
    }

    /// <summary>取一块面板的选中态</summary>
    public bool TryGetViewState(string key, out string value)
    {
        if (_viewStates.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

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
    /// 丢掉某个路由下所有页面/面板的现场（页签被关掉时用）。
    /// </summary>
    /// <remarks>
    /// 键形如 <c>bc:grid-state:{路由}|{控制器}|{列表动作}|{固定过滤}</c>、
    /// <c>bc:view-state:{路由}|{名字}</c>，所以按「前缀 + 路由 + 竖线」匹配；
    /// 用户关掉页签就说明这个页面不必再保留现场——下次打开应该是空查询框 + 重新查一次，
    /// 树面板也要回到「顶级」而不是停在别人上次点的节点上。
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

        var routes = new List<string> { normalized };
        if (normalized.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase))
        {
            routes.Add(normalized[6..]);
        }
        else if (normalized.StartsWith('/'))
        {
            routes.Add("/admin" + normalized);
        }

        var prefixes = routes
            .SelectMany(item => new[] { KeyPrefix + item + "|", ViewStatePrefix + item + "|" })
            .ToList();

        var keys = _states.Keys
            .Where(key => prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        foreach (var key in keys)
        {
            _states.Remove(key);
        }

        var viewKeys = _viewStates.Keys
            .Where(key => prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        foreach (var key in viewKeys)
        {
            _viewStates.Remove(key);
        }

        return keys.Count + viewKeys.Count;
    }

    /// <summary>
    /// 拼一块面板选中态的键：同一个页签（路由）下按名字区分。
    /// </summary>
    /// <remarks>路由取不到（空）时照样返回键，只是不会按页签关闭被清掉，与网格现场的口径一致。</remarks>
    public static string BuildViewStateKey(string? route, string name)
        => ViewStatePrefix + NormalizeRoute(route) + "|" + name;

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
