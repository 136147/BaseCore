using System.Globalization;
using System.Text.Json;

namespace BaseCore.Admin.Components.Shared;

/// <summary>
/// 首页菜单搜索：把当前账号可见的菜单页签摊平成候选，输入关键词筛选、上下键选择、回车/点击直接跳转。
/// </summary>
/// <remarks>
/// 候选口径必须和 <see cref="Layout.NavMenu"/> 保持一致：带子节点的节点是折叠目录（点了不导航），
/// 只有叶子且带 Path 的才可打开；所属应用不是内置 /admin 的走 extapp 承载页。
/// 搜索历史存在浏览器 localStorage 里，按作用域 + 租户 + 账号隔离，最多保留 10 条。
/// </remarks>
public partial class HomeMenuSearch : IAsyncDisposable
{
    private const int MaxHistory = 10;

    /// <summary>当前账号可见的菜单树（来自登录态缓存的 MyMenus）。</summary>
    [Parameter]
    public IReadOnlyList<MenuTreeOut>? Menus { get; set; }

    /// <summary>当前会话（历史键需要租户与账号；为空时历史功能降级）。</summary>
    [Parameter]
    public UiSession? Session { get; set; }

    /// <summary>历史作用域：<c>tenant</c> / <c>platform</c>，避免租户首页与平台首页共用一份历史。</summary>
    [Parameter]
    public string Scope { get; set; } = "tenant";

    /// <summary>输入框占位文案。</summary>
    [Parameter]
    public string Placeholder { get; set; } = "搜索菜单页签，选中后直接打开";

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    private ElementReference _root;
    private ElementReference _input;
    private DotNetObjectReference<HomeMenuSearch>? _self;
    private List<MenuEntry> _pages = [];
    private List<MenuEntry> _visible = [];
    private List<HistoryEntry> _history = [];
    private string _query = string.Empty;
    private string _historyKey = string.Empty;
    private bool _open;
    private int _active = -1;
    private bool _dismissHooked;
    private bool _scrollPending;
    private bool _picking;

    protected override void OnParametersSet()
    {
        RebuildPages();
        ApplyFilter();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _self = DotNetObjectReference.Create(this);
        }

        await EnsureHistoryAsync();

        if (_scrollPending)
        {
            _scrollPending = false;
            try
            {
                await JS.InvokeVoidAsync("bcHomeSearch.scrollActive");
            }
            catch (Exception)
            {
                // 脚本未就绪（理论上首次交互式渲染后就有）：滚动定位失败不影响搜索
            }
        }

        await SyncDismissAsync();
    }

    /// <summary>
    /// 首次拿到会话后加载历史；会话里的账号变化（例如同一电路内重新登录）时按新键重载。
    /// </summary>
    private async Task EnsureHistoryAsync()
    {
        if (_self is null || Session is null || string.IsNullOrWhiteSpace(Session.Account))
        {
            return;
        }

        var key = BuildHistoryKey();
        if (string.Equals(key, _historyKey, StringComparison.Ordinal))
        {
            return;
        }

        _historyKey = key;

        string? json = null;
        try
        {
            json = await JS.InvokeAsync<string?>("bcHomeSearch.historyLoad", key);
        }
        catch (Exception)
        {
            // 浏览器禁用 localStorage / 脚本未就绪：历史功能降级，不影响搜索
        }

        _history = ParseHistory(json);
        await InvokeAsync(StateHasChanged);
    }

    /// <summary>菜单树摊平：只保留叶子页签，目录节点只作为面包屑分组。</summary>
    private void RebuildPages()
    {
        var pages = new List<MenuEntry>();
        if (Menus is not null)
        {
            var trail = new List<string>();
            foreach (var menu in Menus)
            {
                CollectPages(menu, trail, pages);
            }
        }

        // 父子菜单允许同路径（见 MainLayout.TryCollectMenuAncestors）：候选按地址去重，只留第一条
        _pages = pages
            .GroupBy(p => p.Href, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static void CollectPages(MenuTreeOut node, List<string> trail, List<MenuEntry> sink)
    {
        if (node is null)
        {
            return;
        }

        if (node.Children is { Count: > 0 })
        {
            trail.Add(node.Name ?? string.Empty);
            foreach (var child in node.Children)
            {
                CollectPages(child, trail, sink);
            }

            trail.RemoveAt(trail.Count - 1);
            return;
        }

        // Type == 2 是按钮；导航树里正常不会出现，防御一下
        if (node.Type == 2 || string.IsNullOrWhiteSpace(node.Path))
        {
            return;
        }

        var path = node.Path.Trim();
        sink.Add(new MenuEntry(
            Name: string.IsNullOrWhiteSpace(node.Name) ? path : node.Name,
            Group: string.Join(" / ", trail),
            Path: path,
            Href: BuildHref(node, path),
            Icon: node.Icon,
            NewWindow: node.OpenMode == 1,
            Code: node.Code));
    }

    /// <summary>
    /// 与 <see cref="Layout.NavMenu"/> 同一个地址口径：内置界面走 Blazor 路由，外部应用走承载页。
    /// </summary>
    private static string BuildHref(MenuTreeOut item, string path)
    {
        if (!IsExternalApp(item))
        {
            return "/admin" + (path.StartsWith('/') ? path : "/" + path);
        }

        var code = string.IsNullOrWhiteSpace(item.Code)
            ? item.Id.ToString(CultureInfo.InvariantCulture)
            : item.Code;
        return "/admin/extapp/" + code;
    }

    /// <summary>
    /// 是否交给 iframe 承载页打开（与 NavMenu.IsExternalApp 完全一致，别只改一边）。
    /// </summary>
    private static bool IsExternalApp(MenuTreeOut item)
    {
        if (string.IsNullOrWhiteSpace(item.AppCode))
        {
            return false;
        }

        var url = item.AppUrl?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (string.Equals(item.AppCode, "local", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var normalized = url.TrimEnd('/');
        return !string.Equals(normalized, "/admin", StringComparison.OrdinalIgnoreCase)
               && !string.Equals(normalized, "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按空白拆词，每个词都要命中（名称 / 分组 / 路径 / 编码任一处包含）。</summary>
    private void ApplyFilter()
    {
        var query = _query.Trim();
        if (query.Length == 0)
        {
            _visible = _pages;
        }
        else
        {
            var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _visible = _pages
                .Where(p => tokens.All(t => p.SearchText.Contains(t, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (!_open)
        {
            _active = -1;
            return;
        }

        if (_visible.Count == 0)
        {
            _active = -1;
        }
        else if (_active < 0 || _active >= _visible.Count)
        {
            _active = 0;
        }
    }

    private void OnQueryChanged()
    {
        _open = true;
        ApplyFilter();
    }

    private void OpenPanel()
    {
        _open = true;
        ApplyFilter();
    }

    private async Task ClearQuery()
    {
        _query = string.Empty;
        _open = true;
        ApplyFilter();

        try
        {
            await _input.FocusAsync();
        }
        catch (Exception)
        {
            // 元素尚未挂到文档（预渲染）：忽略
        }
    }

    private async Task OnKeyDown(KeyboardEventArgs args)
    {
        switch (args.Key)
        {
            case "ArrowDown":
                if (!_open)
                {
                    _open = true;
                    ApplyFilter();
                }
                else if (_visible.Count > 0)
                {
                    _active = (_active + 1) % _visible.Count;
                }

                _scrollPending = _open;
                break;

            case "ArrowUp":
                if (!_open)
                {
                    _open = true;
                    ApplyFilter();
                }
                else if (_visible.Count > 0)
                {
                    _active = _active <= 0 ? _visible.Count - 1 : _active - 1;
                }

                _scrollPending = _open;
                break;

            case "Enter":
                if (_open && _visible.Count > 0)
                {
                    var index = _active >= 0 && _active < _visible.Count ? _active : 0;
                    await PickAsync(_visible[index]);
                }

                break;

            case "Escape":
                _open = false;
                break;
        }
    }

    /// <summary>选中一个页签：记历史、收起面板，再按菜单配置在页签内或新窗口打开。</summary>
    private async Task PickAsync(MenuEntry item)
    {
        if (_picking)
        {
            return;
        }

        _picking = true;
        _open = false;
        RememberHistory(item);

        try
        {
            await SaveHistoryAsync();

            if (item.NewWindow)
            {
                await JS.InvokeVoidAsync("bcHomeSearch.openInNewWindow", item.Href);
                return;
            }

            Navigation.NavigateTo(item.Href);
        }
        finally
        {
            _picking = false;
        }
    }

    private void RememberHistory(MenuEntry item)
    {
        if (string.IsNullOrEmpty(_historyKey) || Session is null || string.IsNullOrWhiteSpace(Session.Account))
        {
            return;
        }

        _history.RemoveAll(x => string.Equals(x.Href, item.Href, StringComparison.OrdinalIgnoreCase));
        _history.Insert(0, new HistoryEntry
        {
            Href = item.Href,
            Name = item.Name,
            At = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });

        if (_history.Count > MaxHistory)
        {
            _history.RemoveRange(MaxHistory, _history.Count - MaxHistory);
        }
    }

    /// <summary>历史条目只展示当前菜单里仍然能打开的那些（权限被收掉/菜单下线的自然消失）。</summary>
    private List<MenuEntry> HistoryItems
    {
        get
        {
            if (_history.Count == 0 || _pages.Count == 0)
            {
                return [];
            }

            var result = new List<MenuEntry>(Math.Min(MaxHistory, _history.Count));
            foreach (var entry in _history)
            {
                var page = _pages.FirstOrDefault(p => string.Equals(p.Href, entry.Href, StringComparison.OrdinalIgnoreCase));
                if (page is null || result.Contains(page))
                {
                    continue;
                }

                result.Add(page);
                if (result.Count >= MaxHistory)
                {
                    break;
                }
            }

            return result;
        }
    }

    private async Task ClearHistoryAsync()
    {
        _history.Clear();
        if (string.IsNullOrEmpty(_historyKey))
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("bcHomeSearch.historyClear", _historyKey);
        }
        catch (Exception)
        {
            // 浏览器禁用 localStorage：内存里已清空，界面立即生效
        }
    }

    private async Task SaveHistoryAsync()
    {
        if (string.IsNullOrEmpty(_historyKey))
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("bcHomeSearch.historySave", _historyKey, JsonSerializer.Serialize(_history));
        }
        catch (Exception)
        {
            // 浏览器禁用 localStorage：历史只在本次页面内有效
        }
    }

    private string BuildHistoryKey()
        => $"bc.home-search.v1:{Scope}:{Session?.TenantId ?? string.Empty}:{Session?.Account ?? string.Empty}";

    private static List<HistoryEntry> ParseHistory(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var list = JsonSerializer.Deserialize<List<HistoryEntry>>(json);
            if (list is null)
            {
                return [];
            }

            return list
                .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Href))
                .GroupBy(x => x.Href, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(x => x.At).First())
                .OrderByDescending(x => x.At)
                .Take(MaxHistory)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 面板展开时挂「点别处就收起」，收起时摘掉（layout.js 的 bcHomeSearch）。
    /// 「点外面」那条路径里 JS 会先自己摘监听再回调 <see cref="CloseFromOutside"/>，所以这里用
    /// _dismissHooked 记一份，避免重复挂/漏摘。
    /// </summary>
    private async Task SyncDismissAsync()
    {
        if (_self is null)
        {
            return;
        }

        try
        {
            if (_open && !_dismissHooked)
            {
                _dismissHooked = await JS.InvokeAsync<bool>("bcHomeSearch.watch", _root, _self);
            }
            else if (!_open && _dismissHooked)
            {
                _dismissHooked = false;
                await JS.InvokeVoidAsync("bcHomeSearch.unwatch", _root);
            }
        }
        catch (Exception)
        {
            // 预渲染/脚本未就绪：面板仍可用 Esc 或再点输入框收起
            _dismissHooked = false;
        }
    }

    /// <summary>点输入框以外区域（或按 Esc）时由 layout.js 回调，收起候选面板。</summary>
    [JSInvokable]
    public async Task CloseFromOutside()
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        _dismissHooked = false;
        await InvokeAsync(StateHasChanged);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_dismissHooked)
            {
                await JS.InvokeVoidAsync("bcHomeSearch.unwatch", _root);
            }
        }
        catch (Exception)
        {
            // 电路释放过程中浏览器端可能已不可用
        }

        _dismissHooked = false;
        _self?.Dispose();
    }

    /// <summary>一个可打开的菜单页签。</summary>
    private sealed record MenuEntry(
        string Name,
        string Group,
        string Path,
        string Href,
        string? Icon,
        bool NewWindow,
        string? Code)
    {
        public string SearchText
            => string.Join(' ', new[] { Name, Group, Path, Code }.Where(s => !string.IsNullOrWhiteSpace(s)));

        public string FullTitle
            => string.IsNullOrWhiteSpace(Group) ? $"{Name} · {Path}" : $"{Group} / {Name} · {Path}";
    }

    /// <summary>localStorage 里的一条历史（JSON 字段名保持短小）。</summary>
    private sealed class HistoryEntry
    {
        public string Href { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public long At { get; set; }
    }
}
