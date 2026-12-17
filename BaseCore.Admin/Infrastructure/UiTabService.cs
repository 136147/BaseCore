namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 一个内容区页签
/// </summary>
public sealed class UiTab
{
    /// <summary>页签对应的绝对路径（含路由前缀，如 /admin/sys/user）</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>页签标题（取自菜单名称，取不到时用路由兜底）</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>是否允许关闭（首页固定一个不可关闭的页签）</summary>
    public bool Closable { get; init; } = true;
}

/// <summary>
/// 内容区页签状态：记录本次会话访问过的路由，支持切换、关闭、关闭全部。
/// </summary>
/// <remarks>
/// 纯界面状态，按电路（Scoped）存活，不落库：
/// 刷新页面后页签会按菜单重新长出来（默认只留首页），这比“刷新后残留一堆上次的页签”更符合直觉。
/// </remarks>
public sealed class UiTabService
{
    private readonly List<UiTab> _tabs = [];

    /// <summary>首页页签（固定、不可关闭），第一次注册时确定</summary>
    private UiTab? _home;

    /// <summary>页签集合变化时触发（布局用它重绘）</summary>
    public event Action? Changed;

    /// <summary>
    /// 页签被关掉时触发，参数是被关掉的路由。
    /// </summary>
    /// <remarks>
    /// 关页签等于「这个页面的现场作废」：布局收到通知后要把它残留的网格现场 / 查询条件缓存清掉，
    /// 否则下次再打开这个页面会把上次输入的条件和数据行又贴出来。
    /// </remarks>
    public event Action<IReadOnlyList<string>>? Closed;

    /// <summary>全部页签（含首页）</summary>
    public IReadOnlyList<UiTab> Tabs => _tabs;

    /// <summary>当前激活的页签</summary>
    public UiTab? Active { get; private set; }

    /// <summary>
    /// 设置首页页签：登录后内容区第一屏就是它，且永远不可关闭。
    /// </summary>
    public void SetHome(string path, string title)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var home = new UiTab { Path = Normalize(path), Title = string.IsNullOrWhiteSpace(title) ? "首页" : title, Closable = false };
        if (_home is not null && string.Equals(_home.Path, home.Path, StringComparison.OrdinalIgnoreCase))
        {
            _home = home;
            return;
        }

        _home = home;
        if (_tabs.Count == 0)
        {
            _tabs.Add(home);
            Active = home;
            Changed?.Invoke();
            return;
        }

        // 首页变了（例如换了身份），把旧的首页页签换掉
        var index = _tabs.FindIndex(x => !x.Closable);
        if (index >= 0)
        {
            _tabs[index] = home;
        }
        else
        {
            _tabs.Insert(0, home);
        }

        if (Active is null || !Active.Closable)
        {
            Active = home;
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// 用预渲染阶段记下来的页签把状态补回来（电路刚建立时调用）。
    /// </summary>
    /// <remarks>
    /// 为什么需要：全站是「预渲染 + 交互式接管」，两者是两个 DI 作用域，本服务是 Scoped。
    /// 预渲染已经把首页页签画进 HTML 了，电路里的新实例却是空的 —— 接管那一刻页签条整条消失，
    /// 等 SetHome 跑完再长回来，用户看到的就是「首页标签闪两次」（CDP 实测：1→0→1，450ms 处为 0）。
    /// </remarks>
    public void Restore(IEnumerable<UiTab>? tabs)
    {
        if (tabs is null || _tabs.Count > 0)
        {
            return;
        }

        foreach (var tab in tabs)
        {
            if (string.IsNullOrWhiteSpace(tab.Path))
            {
                continue;
            }

            var copy = new UiTab
            {
                Path = Normalize(tab.Path),
                Title = string.IsNullOrWhiteSpace(tab.Title) ? Normalize(tab.Path) : tab.Title,
                Closable = tab.Closable
            };

            _tabs.Add(copy);
            if (!copy.Closable && _home is null)
            {
                _home = copy;
            }
        }

        Active = _tabs.FirstOrDefault();
    }

    /// <summary>
    /// 记录一次导航：页签不存在就追加，存在就激活。
    /// </summary>
    public void Activate(string path, string title)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var normalized = Normalize(path);
        var existing = _tabs.FirstOrDefault(x => string.Equals(x.Path, normalized, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new UiTab
            {
                Path = normalized,
                Title = string.IsNullOrWhiteSpace(title) ? normalized : title,
                Closable = true
            };
            _tabs.Add(existing);
        }
        else if (!string.IsNullOrWhiteSpace(title) && !existing.Closable)
        {
            existing = new UiTab { Path = existing.Path, Title = title, Closable = existing.Closable };
            var index = _tabs.IndexOf(_tabs.First(x => string.Equals(x.Path, normalized, StringComparison.OrdinalIgnoreCase)));
            _tabs[index] = existing;
        }

        Active = existing;
        Changed?.Invoke();
    }

    /// <summary>
    /// 关闭页签，返回关闭后应该跳转到的路径（null 表示不用跳）。
    /// </summary>
    public string? Close(string path)
    {
        var normalized = Normalize(path);
        var target = _tabs.FirstOrDefault(x => string.Equals(x.Path, normalized, StringComparison.OrdinalIgnoreCase));
        if (target is null || !target.Closable)
        {
            return null;
        }

        var index = _tabs.IndexOf(target);
        _tabs.Remove(target);
        RaiseClosed([target]);

        if (_tabs.Count == 0 && _home is not null)
        {
            _tabs.Add(_home);
        }

        var wasActive = string.Equals(Active?.Path, normalized, StringComparison.OrdinalIgnoreCase);
        if (!wasActive)
        {
            Changed?.Invoke();
            return null;
        }

        // 激活左侧相邻页签（没有就用第一个），关闭后不留在空白页
        var nextIndex = Math.Clamp(index - 1, 0, _tabs.Count - 1);
        Active = _tabs[nextIndex];
        Changed?.Invoke();
        return Active.Path;
    }

    /// <summary>关闭当前页签以外的所有页签，返回应该跳转到的路径</summary>
    public string? CloseOthers()
    {
        var keep = Active;
        var removed = _tabs.Where(x => x.Closable && !ReferenceEquals(x, keep)).ToList();
        _tabs.RemoveAll(x => x.Closable && !ReferenceEquals(x, keep));
        RaiseClosed(removed);
        if (_tabs.Count == 0 && _home is not null)
        {
            _tabs.Add(_home);
        }

        Active = keep ?? _tabs.FirstOrDefault();
        Changed?.Invoke();
        return Active?.Path;
    }

    /// <summary>关闭全部（只留首页），返回应该跳转到的路径</summary>
    public string? CloseAll()
    {
        var removed = _tabs.Where(x => x.Closable).ToList();
        _tabs.RemoveAll(x => x.Closable);
        RaiseClosed(removed);
        if (_home is not null && !_tabs.Any(x => string.Equals(x.Path, _home.Path, StringComparison.OrdinalIgnoreCase)))
        {
            _tabs.Insert(0, _home);
        }

        Active = _tabs.FirstOrDefault();
        Changed?.Invoke();
        return Active?.Path;
    }

    /// <summary>页签已经没有了（比如菜单被删）时清掉</summary>
    public void RemoveMissing(Func<string, bool> exists)
    {
        var removed = _tabs.Where(x => x.Closable && !exists(x.Path)).ToList();
        if (removed.Count == 0)
        {
            return;
        }

        _tabs.RemoveAll(x => x.Closable && !exists(x.Path));
        RaiseClosed(removed);

        if (Active is null || !_tabs.Contains(Active))
        {
            Active = _tabs.FirstOrDefault();
        }

        Changed?.Invoke();
    }

    /// <summary>把被关掉的路由播出去（去重、忽略空路由）</summary>
    private void RaiseClosed(IEnumerable<UiTab> removed)
    {
        var paths = removed
            .Select(x => x.Path)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (paths.Count > 0)
        {
            Closed?.Invoke(paths);
        }
    }

    private static string Normalize(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length > 1 && trimmed.EndsWith('/'))
        {
            trimmed = trimmed.TrimEnd('/');
        }

        return trimmed;
    }
}
