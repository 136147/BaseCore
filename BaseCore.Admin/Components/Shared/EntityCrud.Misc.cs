// EntityCrud（partial）：其余：权限、行选中、列表加载与分页、查询现场/页签缓存、导入导出、JS 互操作、垃圾站
// 由 EntityCrud.razor 的 @code 区块机械搬迁而来：逐行原样，仅去掉 @code 包裹与首尾空行，未改任何逻辑。
// 类型解析范围与原 .razor 完全一致：
//   ① BaseCore.Admin/GlobalUsing.cs 的 global using 已覆盖 Microsoft.AspNetCore.Components(.Web/.Forms/.Routing)、
//      Microsoft.JSInterop、System.Text.Json、BaseCore.Admin.Infrastructure、BaseCore.DBCore.ViewModel；
//   ② 下面 9 条与 Components/_Imports.razor 一一对应（.razor 的 @using 不作用于 .cs，必须显式重复一遍）。
using BootstrapBlazor.Components;
using BaseCore.Admin.Extensions;
using BaseCore.Admin.Components;
using BaseCore.Admin.Components.Layout;
using BaseCore.Admin.Components.Shared;
using BaseCore.Admin.Components.Pages.Sys;
using BaseCore.Admin.Components.Pages.Plat;
using BaseCore.Admin.Components.Pages;
using Microsoft.AspNetCore.Components.Web.Virtualization;

namespace BaseCore.Admin.Components.Shared;

public partial class EntityCrud
{
    /// <summary>行点击：把整行交给父组件（主子结构靠它刷新子表），有回调才响应</summary>
    private async Task SelectRowAsync(Dictionary<string, JsonElement> row)
    {
        if (!RowSelected.HasDelegate)
        {
            return;
        }

        await RowSelected.InvokeAsync(row);
    }

    /// <summary>当前生效的每页条数：用户选过就用用户的，否则用页面参数</summary>
    private int EffectivePageSize => _userPageSize is > 0 ? _userPageSize!.Value : PageSize;

    /// <summary>下拉里要展示的每页条数（页面默认值不在 10/20/50/100 里时也补进去）</summary>
    private IEnumerable<int> PageSizeOptions()
        => PageSizeChoices.Contains(PageSize) ? PageSizeChoices : PageSizeChoices.Append(PageSize).OrderBy(x => x);

    /// <summary>切换每页条数：回到第一页重查，并把选择记进用户偏好</summary>
    private async Task OnPageSizeChangedAsync(ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), out var size) || size <= 0)
        {
            return;
        }

        _userPageSize = size;
        _pageIndex = 1;
        _loading = true;
        await LoadAsync();
        _loading = false;
        await SavePrefsAsync();
        StateHasChanged();
    }

    private async Task ResolvePermissionsAsync()
    {
        if (string.IsNullOrWhiteSpace(PermissionPrefix))
        {
            _canCreate = AllowCreate ?? true;
            _canEdit = AllowEdit ?? true;
            _canDelete = AllowDelete ?? true;
            _canTemplate = true;
            _canExport = true;
            _canImport = true;
            return;
        }

        var session = await SessionAccessor.GetAsync();
        var isSuper = session?.IsSuperAdmin == true;
        bool Has(string action)
            => isSuper || (session?.PermissionCodes?.Any(code => string.Equals(code, PermissionPrefix + ":" + action, StringComparison.OrdinalIgnoreCase)) ?? false);

        _canCreate = AllowCreate ?? Has("add");
        _canEdit = AllowEdit ?? Has("upd");
        _canDelete = AllowDelete ?? Has("del");
        // 导入导出属于敏感动作：模板/导出/导入各自一个权限码，勾了才出现
        _canTemplate = Has("template");
        _canExport = Has("export");
        _canImport = Has("import");

        // 权限算完再叠加导入配置的能力开关：这两个方法谁先跑不该影响结果，
        // 所以这里（权限重置之后）再收窄一次，否则“只导出的日志配置”会被权限重置成三按钮齐全。
        if (_transferConfig is not null)
        {
            ApplyTransferFlags(_transferConfig);
        }
    }

    private string ListPath => $"/api/{Controller}/{ListAction}";

    /// <summary>
    /// 查询条件快照：切换页签 / 刷新页面后按它把关键字、页码、每页条数、排序、枚举筛选恢复回去。
    /// </summary>
    private sealed class QueryStateSnapshot
    {
        public string? Keyword { get; set; }
        public int PageIndex { get; set; }
        public int? PageSize { get; set; }
        public string? SortField { get; set; }
        public bool SortDesc { get; set; }
        public Dictionary<string, string>? EnumFilters { get; set; }
        /// <summary>表头查询行 / 快捷查询条里的文本、数字、单日期条件（以前漏存，切回来控件是空的）</summary>
        public Dictionary<string, string>? ColumnFilters { get; set; }
        /// <summary>日期范围条件的结束日期（以前漏存）</summary>
        public Dictionary<string, string>? ColumnFilterTo { get; set; }
        /// <summary>创建时间起（以前漏存）</summary>
        public string? CreatedFrom { get; set; }
        /// <summary>创建时间止（以前漏存）</summary>
        public string? CreatedTo { get; set; }
    }

    /// <summary>
    /// 恢复上次的查询条件。
    /// </summary>
    /// <remarks>
    /// 只在 sessionStorage 里记（按浏览器标签页隔离，关掉标签页就没了），不落库；
    /// 键里带上固定过滤条件，所以同一个控制器在不同页签/不同主子结构下互不干扰。
    /// 菜单打开「切换时刷新界面」时不恢复，并把旧快照删掉——这就是菜单上那个开关的作用。
    /// </remarks>
    private async Task RestoreQueryStateAsync()
    {
        _queryStateKey = BuildQueryStateKey();
        if (string.IsNullOrWhiteSpace(_queryStateKey))
        {
            return;
        }

        // 菜单勾了「切换时刷新界面」：两层缓存都清掉，本次一定重新查——这就是菜单上那个开关的作用
        if (await IsRefreshOnRouteSwitchAsync())
        {
            System.Console.WriteLine($"[EntityCrud] 菜单勾了「切换时刷新界面」，清缓存 {_queryStateKey}");
            GridTabCache.Remove(_queryStateKey);
            try
            {
                await JS.InvokeVoidAsync("sessionStorage.removeItem", _queryStateKey);
            }
            catch (Exception ex)
            {
                System.Console.WriteLine($"[EntityCrud] 清除查询条件失败：{ex.Message}");
            }

            return;
        }

        // 先看「页签级网格现场」：切页签回来走这条，行和查询条件整份还原，连列表接口都不请求。
        // 这一步放在 try 外面：它不依赖 JavaScript，浏览器禁了 sessionStorage 时照样能用。
        if (GridTabCache.TryGet(_queryStateKey, out var tabState))
        {
            // 留一行日志便于排查「切页签为什么还查了一次」：有这行说明走的是缓存，没有就是没命中
            System.Console.WriteLine($"[EntityCrud] 页签现场命中 {_queryStateKey}");
            ApplyTabState(tabState);
            return;
        }

        System.Console.WriteLine($"[EntityCrud] 页签现场未命中 {_queryStateKey}");

        try
        {
            var json = await JS.InvokeAsync<string?>("sessionStorage.getItem", _queryStateKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var state = JsonSerializer.Deserialize<QueryStateSnapshot>(json, PrefJson);
            if (state is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(state.Keyword))
            {
                _keyword = state.Keyword;
            }

            if (state.PageIndex > 0)
            {
                _pageIndex = state.PageIndex;
            }

            if (state.PageSize is > 0)
            {
                _userPageSize = state.PageSize;
            }

            if (!string.IsNullOrWhiteSpace(state.SortField))
            {
                _sortField = state.SortField;
                _sortDesc = state.SortDesc;
            }

            if (state.EnumFilters is not null)
            {
                ApplyFilterValues(_enumFilters, state.EnumFilters);
            }

            if (state.ColumnFilters is not null)
            {
                ApplyFilterValues(_columnFilters, state.ColumnFilters);
            }

            if (state.ColumnFilterTo is not null)
            {
                ApplyFilterValues(_columnFilterTo, state.ColumnFilterTo);
            }

            if (!string.IsNullOrWhiteSpace(state.CreatedFrom))
            {
                _createdFrom = state.CreatedFrom;
            }

            if (!string.IsNullOrWhiteSpace(state.CreatedTo))
            {
                _createdTo = state.CreatedTo;
            }
        }
        catch (Exception ex)
        {
            // 浏览器禁用了 sessionStorage 之类的情况：不能因为“记住查询条件”把列表一起打死
            System.Console.WriteLine($"[EntityCrud] 恢复查询条件失败：{ex.Message}");
        }
    }

    /// <summary>把当前查询条件写进 sessionStorage（键由路由 + 控制器 + 固定过滤组成）</summary>
    private async Task PersistQueryStateAsync()
    {
        if (string.IsNullOrWhiteSpace(_queryStateKey))
        {
            return;
        }

        try
        {
            var state = new QueryStateSnapshot
            {
                Keyword = _keyword,
                PageIndex = _pageIndex,
                PageSize = _userPageSize,
                SortField = _sortField,
                SortDesc = _sortDesc,
                EnumFilters = _enumFilters.Count == 0 ? null : new Dictionary<string, string>(_enumFilters, StringComparer.OrdinalIgnoreCase),
                ColumnFilters = _columnFilters.Count == 0 ? null : new Dictionary<string, string>(_columnFilters, StringComparer.OrdinalIgnoreCase),
                ColumnFilterTo = _columnFilterTo.Count == 0 ? null : new Dictionary<string, string>(_columnFilterTo, StringComparer.OrdinalIgnoreCase),
                CreatedFrom = _createdFrom,
                CreatedTo = _createdTo
            };

            await JS.InvokeVoidAsync("sessionStorage.setItem", _queryStateKey, JsonSerializer.Serialize(state, PrefJson));
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[EntityCrud] 保存查询条件失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 把「页签级网格现场」整份还原：行 + 全部查询条件 + 分页排序。
    /// </summary>
    /// <remarks>
    /// 还原后本页签的控件（关键字、快捷查询条、表头查询行、日期范围）全部是用户离开时的样子，
    /// 并且 <see cref="_restoredFromTabCache"/> 会让后面的行缓存比对直接放行——于是不再请求列表接口。
    /// </remarks>
    private void ApplyTabState(UiGridTabState state)
    {
        if (!string.IsNullOrWhiteSpace(state.Keyword))
        {
            _keyword = state.Keyword;
        }

        if (state.PageIndex > 0)
        {
            _pageIndex = state.PageIndex;
        }

        if (state.PageSize is > 0)
        {
            _userPageSize = state.PageSize;
        }

        if (!string.IsNullOrWhiteSpace(state.SortField))
        {
            _sortField = state.SortField;
            _sortDesc = state.SortDesc;
        }

        ApplyFilterValues(_enumFilters, state.EnumFilters);
        ApplyFilterValues(_columnFilters, state.ColumnFilters);
        ApplyFilterValues(_columnFilterTo, state.ColumnFilterTo);
        _createdFrom = state.CreatedFrom;
        _createdTo = state.CreatedTo;

        _rows.Clear();
        _rows.AddRange(state.Rows);
        _totalCount = state.TotalCount;
        _totalPages = state.TotalPages;
        // 数据换了一批：版本号 +1，让行内按钮组件按新数据重建（见 _dataVersion 注释）
        _dataVersion++;
        _rowsFromCache = true;
        _firstQueryDone = true;
        _jumpText = _pageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _restoredFromTabCache = true;
        // 等待层初值是「盖着」（首帧不能先闪一下空表），平时靠 LoadAsync 尾部的 HoldBusyOverlayAsync 撤。
        // 这里整份还原后不会再走 LoadAsync，必须自己收掉，否则页面会一直显示「正在查询」。
        // 序号也要往前走一格，让之前那次还在停留的收尾直接作废。
        _overlaySeq++;
        _busyOverlay = false;
        _loading = false;
    }

    /// <summary>
    /// 把当前现场（行 + 查询条件 + 分页排序）记进 <see cref="UiGridTabCache"/>。
    /// </summary>
    /// <remarks>
    /// 与 sessionStorage 那份快照的区别：这里带行数据，且按电路存活——切页签回来能整份还原，
    /// 不会出现「条件恢复了一半、行缓存签名对不上、于是又查一次」的情况。
    /// </remarks>
    private void PersistTabState()
    {
        if (string.IsNullOrWhiteSpace(_queryStateKey))
        {
            return;
        }

        GridTabCache.Set(_queryStateKey, new UiGridTabState
        {
            PageIndex = _pageIndex,
            PageSize = _userPageSize,
            Keyword = _keyword,
            SortField = _sortField,
            SortDesc = _sortDesc,
            EnumFilters = _enumFilters.Count == 0 ? null : new Dictionary<string, string>(_enumFilters, StringComparer.OrdinalIgnoreCase),
            ColumnFilters = _columnFilters.Count == 0 ? null : new Dictionary<string, string>(_columnFilters, StringComparer.OrdinalIgnoreCase),
            ColumnFilterTo = _columnFilterTo.Count == 0 ? null : new Dictionary<string, string>(_columnFilterTo, StringComparer.OrdinalIgnoreCase),
            CreatedFrom = _createdFrom,
            CreatedTo = _createdTo,
            TotalCount = _totalCount,
            TotalPages = _totalPages,
            // 克隆一份：JsonElement 可能挂在接口层那个 JsonDocument 上，原样留着等切页签时再读会踩「文档已释放」
            Rows = _rows
                .Select(row => row.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.OrdinalIgnoreCase))
                .ToList()
        });
    }

    /// <summary>
    /// 输入框改了但还没点「查询」时，把查询条件补写进二层缓存（不重查列表）。
    /// </summary>
    /// <remarks>
    /// 现场只在列表请求成功时写，所以「输入关键字 → 直接切走页签 → 切回来」时输入框会是空的。
    /// 这里在输入之后补写条件（行数据保持上次的），切回来就能看到刚输入的内容。
    /// sessionStorage 那份只在条件真变了才写，避免每个按键都跨一次 JS。
    /// </remarks>
    private async Task PersistTabConditionsAsync()
    {
        PersistTabConditions();
        if (string.Equals(_lastPersistedConditions, ConditionStamp, StringComparison.Ordinal))
        {
            return;
        }

        _lastPersistedConditions = ConditionStamp;
        await PersistQueryStateAsync();
    }

    /// <summary>把当前查询条件同步进页签现场（行数据不动）</summary>
    private void PersistTabConditions()
    {
        if (string.IsNullOrWhiteSpace(_queryStateKey)
            || !GridTabCache.TryGet(_queryStateKey, out var state))
        {
            return;
        }

        state.Keyword = _keyword;
        state.EnumFilters = _enumFilters.Count == 0 ? null : new Dictionary<string, string>(_enumFilters, StringComparer.OrdinalIgnoreCase);
        state.ColumnFilters = _columnFilters.Count == 0 ? null : new Dictionary<string, string>(_columnFilters, StringComparer.OrdinalIgnoreCase);
        state.ColumnFilterTo = _columnFilterTo.Count == 0 ? null : new Dictionary<string, string>(_columnFilterTo, StringComparer.OrdinalIgnoreCase);
        state.CreatedFrom = _createdFrom;
        state.CreatedTo = _createdTo;
    }

    /// <summary>当前查询条件的文本指纹，用来判断条件有没有真的变过</summary>
    private string ConditionStamp
    {
        get
        {
            var enums = string.Join(",", _enumFilters.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
            var columns = string.Join(",", _columnFilters.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
            var columnsTo = string.Join(",", _columnFilterTo.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
            return $"{_keyword}|{_createdFrom}|{_createdTo}|{enums}|{columns}|{columnsTo}";
        }
    }

    /// <summary>上一次写进 sessionStorage 的条件指纹</summary>
    private string? _lastPersistedConditions;

    /// <summary>把一份筛选字典写进目标字典（空值不记）</summary>
    private static void ApplyFilterValues(Dictionary<string, string> target, Dictionary<string, string>? source)
    {
        if (source is null)
        {
            return;
        }

        target.Clear();
        foreach (var filter in source)
        {
            if (!string.IsNullOrWhiteSpace(filter.Value))
            {
                target[filter.Key] = filter.Value;
            }
        }
    }

    /// <summary>
    /// 上一次列表结果的缓存：菜单没勾「切换时刷新界面」时，切回页签直接用它渲染，
    /// 不再请求一次列表接口——这是那个开关的另一半作用（勾上 = 每次切回来都重新查）。
    /// </summary>
    private sealed class RowsCacheSnapshot
    {
        public string? Signature { get; set; }
        /// <summary>写缓存时的文档标记：刷新/重新打开页面后它变了，缓存即作废</summary>
        public string? DocToken { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages { get; set; }
        public List<Dictionary<string, JsonElement>>? Rows { get; set; }
    }

    /// <summary>当前文档标记（见 grid.js 的 bcGrid.docToken）；拿不到就当作不能用缓存</summary>
    private async Task<string?> CurrentDocTokenAsync()
    {
        try
        {
            var token = await JS.InvokeAsync<string?>("bcGrid.docToken");
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 列表结果缓存的存储键。带上当前账号：同一个浏览器标签页里退出再换人登录时，
    /// 不能把上一个账号看到的数据行翻出来（sessionStorage 不随登录态失效）。
    /// </summary>
    private string RowsCacheKey(string account) => $"bc:grid-rows:{account}:{_queryStateKey}";

    /// <summary>当前登录账号（取不到就不缓存/不恢复，宁可多查一次也不串号）</summary>
    private async Task<string?> CurrentAccountAsync()
    {
        try
        {
            var session = await SessionAccessor.GetAsync();
            return string.IsNullOrWhiteSpace(session?.Account) ? null : session!.Account!.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>缓存指纹：查询条件、分页、排序任何一项变了，缓存就不算数。</summary>
    private string BuildRowsCacheSignature(string account)
    {
        var parts = new List<string>
        {
            account,
            _queryStateKey ?? string.Empty,
            _pageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
            EffectivePageSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _keyword ?? string.Empty,
            _sortField ?? string.Empty,
            _sortDesc ? "1" : "0",
            _createdFrom ?? string.Empty,
            _createdTo ?? string.Empty
        };

        foreach (var filter in _enumFilters.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            parts.Add("e:" + filter.Key + "=" + filter.Value);
        }

        foreach (var filter in _columnFilters.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            _columnFilterTo.TryGetValue(filter.Key, out var to);
            parts.Add("c:" + filter.Key + "=" + filter.Value + ".." + (to ?? string.Empty));
        }

        return string.Join("|", parts);
    }

    /// <summary>把本次列表结果写进 sessionStorage，供切页签回来时直接渲染。</summary>
    private async Task PersistRowsAsync()
    {
        if (string.IsNullOrWhiteSpace(_queryStateKey))
        {
            return;
        }

        try
        {
            var account = await CurrentAccountAsync();
            if (string.IsNullOrWhiteSpace(account))
            {
                return;
            }

            var docToken = await CurrentDocTokenAsync();
            if (string.IsNullOrWhiteSpace(docToken))
            {
                return;
            }

            var key = RowsCacheKey(account!);
            var snapshot = new RowsCacheSnapshot
            {
                Signature = BuildRowsCacheSignature(account!),
                DocToken = docToken,
                TotalCount = _totalCount,
                TotalPages = _totalPages,
                Rows = new List<Dictionary<string, JsonElement>>(_rows)
            };

            var json = JsonSerializer.Serialize(snapshot, PrefJson);
            // 行数据比查询条件大得多：超限就放弃缓存（宁可下次重新查，也不把会话存储撑爆）
            if (json.Length > 512 * 1024)
            {
                await JS.InvokeVoidAsync("sessionStorage.removeItem", key);
                return;
            }

            await JS.InvokeVoidAsync("sessionStorage.setItem", key, json);
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[EntityCrud] 缓存列表结果失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 切页签回来时尝试直接用上次的结果渲染。
    /// </summary>
    /// <returns>true = 已经用缓存渲染好，不需要再请求列表接口。</returns>
    private async Task<bool> TryRestoreRowsAsync()
    {
        // 行和查询条件已经由「页签级网格现场」整份还原好了：不必再比对 sessionStorage 的旧缓存
        if (_restoredFromTabCache)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(_queryStateKey))
        {
            return false;
        }

        try
        {
            var account = await CurrentAccountAsync();
            if (string.IsNullOrWhiteSpace(account))
            {
                return false;
            }

            // 刷新 / 重新打开页面后文档标记会变：这时必须重新查，不能拿上一份文档的旧行
            var docToken = await CurrentDocTokenAsync();
            if (string.IsNullOrWhiteSpace(docToken))
            {
                return false;
            }

            var key = RowsCacheKey(account!);

            // 菜单勾了「切换时刷新界面」：每次切回来都重新查，顺手把旧缓存丢掉
            if (await IsRefreshOnRouteSwitchAsync())
            {
                await JS.InvokeVoidAsync("sessionStorage.removeItem", key);
                return false;
            }

            var json = await JS.InvokeAsync<string?>("sessionStorage.getItem", key);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            var snapshot = JsonSerializer.Deserialize<RowsCacheSnapshot>(json, PrefJson);
            if (snapshot?.Rows is null
                || !string.Equals(snapshot.DocToken, docToken, StringComparison.Ordinal)
                || !string.Equals(snapshot.Signature, BuildRowsCacheSignature(account!), StringComparison.Ordinal))
            {
                return false;
            }

            _rows.Clear();
            _rows.AddRange(snapshot.Rows);
            _totalCount = snapshot.TotalCount;
            _totalPages = snapshot.TotalPages;
            // 行内按钮组件按 _dataVersion 重建，缓存回来也算“换了一批”
            _dataVersion++;
            _loading = false;
            _busyOverlay = false;
            _rowsFromCache = true;
            // 行是从会话缓存直接渲染回来的：对界面来说「数据已到」，操作列可以一起出现
            _firstQueryDone = true;
            return true;
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[EntityCrud] 恢复列表缓存失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>当前网格查询条件快照的存储键；路由取不到时返回空串（不持久化）</summary>
    private string BuildQueryStateKey()
    {
        if (string.IsNullOrWhiteSpace(Controller))
        {
            return string.Empty;
        }

        var route = NormalizeRoute(new Uri(Navigation.Uri).AbsolutePath);
        if (string.IsNullOrWhiteSpace(route))
        {
            return string.Empty;
        }

        var filterPart = FixedFilters is null
            ? string.Empty
            : string.Join(";", FixedFilters
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => x.Key + "=" + (x.Value?.ToString() ?? string.Empty)));

        return $"bc:grid-state:{route}|{Controller}|{ListAction}|{filterPart}";
    }

    /// <summary>
    /// 当前路由对应的菜单是否勾了「切换时刷新界面」。
    /// </summary>
    /// <remarks>
    /// 菜单表里存的是相对路由（如 /plat/tenant），页面路由是 /admin/plat/tenant，两种都要能匹配上；
    /// 会话里的菜单树来自登录时缓存，改了菜单开关后下一次登录/刷新会话即生效。
    /// </remarks>
    private async Task<bool> IsRefreshOnRouteSwitchAsync()
    {
        var session = await SessionAccessor.GetAsync();
        if (session?.Menus is null || session.Menus.Count == 0)
        {
            return false;
        }

        var route = NormalizeRoute(new Uri(Navigation.Uri).AbsolutePath);
        return FlattenMenus(session.Menus).Any(menu =>
            menu.IsRefreshOnSwitch
            && !string.IsNullOrWhiteSpace(menu.Path)
            && RouteMatches(route, menu.Path!));
    }

    private static IEnumerable<MenuTreeOut> FlattenMenus(IEnumerable<MenuTreeOut> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in FlattenMenus(node.Children))
            {
                yield return child;
            }
        }
    }

    private static string NormalizeRoute(string? path)
    {
        var trimmed = (path ?? string.Empty).Trim();
        if (trimmed.Length > 1)
        {
            trimmed = trimmed.TrimEnd('/');
        }

        return trimmed;
    }

    private static bool RouteMatches(string route, string menuPath)
    {
        var path = menuPath.Trim();
        if (path.Length == 0)
        {
            return false;
        }

        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        path = NormalizeRoute(path);
        return string.Equals(route, path, StringComparison.OrdinalIgnoreCase)
            || string.Equals(route, "/admin" + path, StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadAsync()
    {
        // 每次真正重查列表（点查询 / 刷新 / 换每页条数 / 翻页 / 改排序 / 外部标记变化）都先把网格滚回顶部：
        // 滚动位置留在原地的话，新结果的第一行在视口上方，看起来像「没刷新」。
        await ResetGridScrollAsync();
        // 排查用：每次真正请求列表接口都留一行日志（切页签回来本不该出现这一行）
        System.Console.WriteLine($"[EntityCrud] 列表请求 {new Uri(Navigation.Uri).AbsolutePath} 第 {_pageIndex} 页");
        _loading = true;
        // 这次是真的去请求接口，行不再是缓存来的
        _rowsFromCache = false;
        // 盖等待层 + 领一个收尾序号：这次查询结束后的停留由这个序号负责，
        // 期间若又发起新查询，新的序号会让旧的收尾直接放弃。
        _busyOverlay = true;
        var overlaySeq = ++_overlaySeq;
        _error = null;

        var filters = new List<object>();

        // 排序参数放在最前面：ToOrderByModels 会按 filedParams 的顺序拼 ORDER BY，
        // 空值的 Like 参数不会进入 where（后端会跳过），只贡献排序。
        if (AllowSort && !string.IsNullOrWhiteSpace(_sortField))
        {
            filters.Add(new Dictionary<string, object?>
            {
                ["filedName"] = _sortField,
                ["filedValue"] = string.Empty,
                ["conditionalType"] = 1,
                ["isDesc"] = _sortDesc
            });
        }

        // 固定过滤条件（等值 / 集合）：放在排序参数后面，避免它抢占 ORDER BY 的第一顺位。
        if (FixedFilters is not null)
        {
            foreach (var filter in FixedFilters)
            {
                if (string.IsNullOrWhiteSpace(filter.Key))
                {
                    continue;
                }

                filters.Add(BuildFixedFilterParam(filter.Key, filter.Value));
            }
        }

        // 枚举筛选（状态/类型等）：等值匹配，用户在下拉里选中的才拼进条件
        foreach (var filter in _enumFilters)
        {
            if (string.IsNullOrWhiteSpace(filter.Value))
            {
                continue;
            }

            filters.Add(new Dictionary<string, object?>
            {
                ["filedName"] = filter.Key,
                ["filedValue"] = filter.Value,
                ["conditionalType"] = 0,
                ["isDesc"] = false
            });
        }

        // 模糊查询跟着模糊框绑定的列走（页面没写 SearchField 时是第一个文本列，见 FuzzyFieldName）
        if (!string.IsNullOrWhiteSpace(FuzzyFieldName) && !string.IsNullOrWhiteSpace(_keyword))
        {
            filters.Add(new Dictionary<string, object?>
            {
                ["filedName"] = FuzzyFieldName,
                ["filedValue"] = _keyword,
                ["conditionalType"] = 1,
                ["isDesc"] = false
            });
        }

        // 表头查询行 + 创建时间范围（条件类型按字段类型选，见 AppendQueryRowFilters）
        AppendQueryRowFilters(filters);

        var body = new Dictionary<string, object?>
        {
            ["pageIndex"] = _pageIndex,
            ["pageSize"] = EffectivePageSize,
            ["all"] = false,
            ["queryParams"] = new Dictionary<string, object?> { ["filedParams"] = filters }
        };

        UiApiResult<UiPagedResult<Dictionary<string, JsonElement>>>? result = null;
        try
        {
            result = await Api.PostAsync<UiPagedResult<Dictionary<string, JsonElement>>>(ListPath, body);
        }
        catch (Exception ex)
        {
            // 请求本身炸了（断网 / 401 / 500 抛异常）：也要让下面的收尾执行，否则页面永远停在「正在查询」
            _error = $"加载列表失败：{ex.Message}";
        }

        if (result?.Succeeded == true && result.Data is not null)
        {
            _rows.Clear();
            _rows.AddRange(result.Data.Datas ?? new List<Dictionary<string, JsonElement>>());
            _totalCount = result.Data.TotalCount;
            _totalPages = result.Data.TotalPages;
            // 数据换了一批：版本号 +1，让行内按钮组件按新数据重建（见 _dataVersion 注释）
            _dataVersion++;

            // 记住这次的查询条件：刷新页面 / 切换页签回来时恢复，避免数据“看起来没刷新”
            await PersistQueryStateAsync();
            // 同时缓存这批行：菜单没勾「切换时刷新界面」时，切回页签直接用它渲染，不再请求列表接口
            await PersistRowsAsync();
            // 再记一份「页签级现场」（行 + 查询条件）：切回这个页签时整份还原，
            // 既能不重查列表，也不会把查询控件里已填的值清空
            try
            {
                PersistTabState();
            }
            catch (Exception ex)
            {
                // 写缓存失败不影响本次展示：顶多下次切页签再查一次
                System.Console.WriteLine($"[EntityCrud] 记录页签现场失败：{ex.Message}");
            }

            // 注意：操作反馈现在一律走 Toast（见 ImportAsync / SaveAsync / DeleteAsync），
            // 这里不碰任何提示状态：加载成功后重渲染会把旧提示留在屏幕上，反而是好事。

            // 主子结构：首次加载完成后自动选中第一行，子表立刻按它的主键过滤出数据。
            // 只自动选一次——用户之后手动清空/换行都尊重用户的选择。
            if (SelectFirstRowOnLoad && !_autoSelectedOnce && _rows.Count > 0
                && string.IsNullOrWhiteSpace(SelectedRowKey) && RowSelected.HasDelegate)
            {
                _autoSelectedOnce = true;
                var first = _rows[0];
                await InvokeAsync(() => RowSelected.InvokeAsync(first));
            }
        }
        else
        {
            _rows.Clear();
            _totalCount = 0;
            _totalPages = 0;
            // 失败原因由 UiApiClient 统一弹「接口报错」对话框（固定宽度、带消息ID），这里不再弹气泡
        }

        _loading = false;
        // 接口回来了（成功、失败都算「已返回」）：操作列从下一帧起跟数据一起显示
        _firstQueryDone = true;
        // 页码可能被夹紧或复位（筛选、删除末行、恢复查询条件），输入框跟着当前页走，
        // 否则用户会看到“显示第 3 页、输入框还写着 7”
        _jumpText = _pageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // 数据落地了：这里**不能** await 停留（见 HoldBusyOverlayAsync）。
        // 一旦 await，事件处理器要到 500ms 后才返回，Blazor 只在处理器结束时补一次渲染，
        // 于是「数据行 + 等待层」这一帧根本渲染不出来，用户看到的是等待层和数据同时消失（实测停留 0ms）。
        // 不 await 的话本次处理器立刻返回 → 先渲染「数据已出、等待层还盖着」→ 500ms 后单独收层。
        _ = HoldBusyOverlayAsync(overlaySeq);
    }

    /// <summary>
    /// 把一个固定筛选条件转成列表接口的 filedParam：
    /// <see cref="UiInFilter"/> 走集合条件（6 = IN），其余走等值（0）。
    /// </summary>
    /// <remarks>
    /// 空集合用 id 0 兜底：既不能退化成“不过滤”（会把全表列出来，语义完全反了），
    /// 也不能拼出 <c>IN ()</c> 这种非法 SQL。实体主键是雪花 id，永远不会是 0。
    /// </remarks>
    private static Dictionary<string, object?> BuildFixedFilterParam(string name, object? value)
    {
        const int equalType = 0;
        const int inType = 6;

        if (value is UiInFilter set)
        {
            return new Dictionary<string, object?>
            {
                ["filedName"] = name,
                ["filedValue"] = set.IsEmpty ? "0" : set.ToString(),
                ["conditionalType"] = inType,
                ["isDesc"] = false
            };
        }

        return new Dictionary<string, object?>
        {
            ["filedName"] = name,
            ["filedValue"] = value?.ToString() ?? string.Empty,
            ["conditionalType"] = equalType,
            ["isDesc"] = false
        };
    }

    private bool _transferBusy;

    /// <summary>自动选中首行只做一次（之后的选中/清空由用户决定）</summary>
    private bool _autoSelectedOnce;

    /// <summary>从「导入配置」里解析出来的主表配置编码（子表配置会自动上溯到父配置）</summary>
    private string? _resolvedTransferCode;

    /// <summary>
    /// 「导入配置」里这条配置是否允许显示 模板/导出/导入 按钮（配置的 <c>ShowButtons</c>，null 视为允许）。
    /// </summary>
    /// <remarks>
    /// 每个实体都自动挂按钮之后，会出现“这个实体本来就不该给用户导入”的情况（例如数据字典的字典类型树），
    /// 于是按钮显隐交给导入配置里的「是否显示导入导出按钮」列来控制，不用改页面代码。
    /// </remarks>
    private bool _transferVisible = true;

    /// <summary>实际生效的导入配置编码（永远是主表配置：主子表必须一起导入/导出）</summary>
    private string? EffectiveTransferCode => _transferVisible ? (_resolvedTransferCode ?? TransferCode) : null;

    /// <summary>模板/导出文件名用的名称：优先用页面标题（菜单名），没有就退回配置编码</summary>
    private string TransferFileTitle => string.IsNullOrWhiteSpace(Title)
        ? (EffectiveTransferCode ?? "导入导出")
        : Title!;

    /// <summary>
    /// 解析导入配置编码：
    /// ① 显式给了 <see cref="TransferCode"/> 就用它（但若是子表配置，上溯到父主表配置——
    ///    主子表必须一个文件两个 sheet，导入/导出都按主表配置执行）；
    /// ② 没给就按实体名去「导入配置」里找一条主表配置。
    /// </summary>
    /// <remarks>
    /// 这样“在导入配置页配好一个实体”就等于“该实体的网格立刻有模板/导出/导入按钮”，
    /// 不需要再回页面加参数（数据字典一开始就是因为少了这个参数而没有按钮）。
    /// </remarks>
    private async Task ResolveTransferCodeAsync()
    {
        if (string.IsNullOrWhiteSpace(TransferCode) && string.IsNullOrWhiteSpace(Entity))
        {
            return;
        }

        var result = await Api.PostAsync<List<ImportConfigView>>("/api/UiDataTransfer/Configs", new Dictionary<string, object?>());
        if (!result.Succeeded || result.Data is null)
        {
            return;
        }

        var configs = result.Data;

        if (!string.IsNullOrWhiteSpace(TransferCode))
        {
            _resolvedTransferCode = NormalizeTransferCode(configs, TransferCode);
            ApplyTransferVisibility(configs, TransferCode);
            return;
        }

        var match = configs.FirstOrDefault(x => x.Type == 0 && string.Equals(x.Entity, Entity, StringComparison.OrdinalIgnoreCase));
        _resolvedTransferCode = match?.Code;
        _transferVisible = match?.ShowButtons ?? true;
        if (match is not null)
        {
            _transferConfig = match;
            ApplyTransferFlags(match);
        }
    }

    /// <summary>
    /// 按导入配置的「支持导入 / 支持导出」两个开关收窄按钮。
    /// 只导出的配置（典型是操作日志：日志由服务端写、导入没有意义）不出现模板和导入按钮；
    /// 只导入的配置则不出现导出。两个开关都是 null 时按“都支持”处理，兼容老配置。
    /// </summary>
    private void ApplyTransferFlags(ImportConfigView config)
    {
        var canImport = config.ImportEnabled ?? true;
        var canExport = config.ExportEnabled ?? true;

        _canTemplate = _canTemplate && canImport;
        _canImport = _canImport && canImport;
        _canExport = _canExport && canExport;
    }

    /// <summary>
    /// 按导入配置里的「是否显示导入导出按钮」决定按钮显隐（找不到配置视为显示）。
    /// </summary>
    private void ApplyTransferVisibility(List<ImportConfigView> configs, string code)
    {
        var config = configs.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        if (config is null)
        {
            _transferVisible = true;
            return;
        }

        // 主表听自己的开关；子表（字典项）也听自己的，主表配置可能整体关掉按钮
        _transferVisible = config.ShowButtons ?? true;
        _transferConfig = config;
        ApplyTransferFlags(config);
    }

    /// <summary>把任意一条配置编码规范成“主表配置编码”（子表配置返回它父级主表配置的编码）</summary>
    private static string? NormalizeTransferCode(List<ImportConfigView> configs, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var config = configs.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        if (config is null)
        {
            // 配置被停用/删除：原样返回，让后端给出可读的报错
            return code;
        }

        if (config.Type == 0)
        {
            return config.Code;
        }

        var master = configs.FirstOrDefault(x => x.Type == 0
            && string.Equals(x.Entity, config.ParentEntity, StringComparison.OrdinalIgnoreCase));
        return master?.Code ?? config.Code;
    }

    /// <summary>
    /// 下载导入模板（只有表头 + 默认值示例的空表）。
    /// </summary>
    /// <remarks>
    /// 与导出一样必须走 <c>/admin/api/transfer/template</c> 代理：浏览器里的 Cookie 身份只对
    /// <c>/admin/**</c> 生效，<c>/api/**</c> 只认 Bearer 令牌，直接跳过去只会拿到 401。
    /// </remarks>
    private Task TemplateAsync()
    {
        if (string.IsNullOrWhiteSpace(EffectiveTransferCode))
        {
            return Task.CompletedTask;
        }

        // title 用来给下载的文件命名（菜单名称 + 模板），不再用表名/实体编码
        Navigation.NavigateTo(
            $"/admin/api/transfer/template?code={Uri.EscapeDataString(EffectiveTransferCode!)}&title={Uri.EscapeDataString(TransferFileTitle)}",
            forceLoad: true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 导出当前配置的 Excel（浏览器直接下载）。
    /// </summary>
    /// <remarks>
    /// 目标必须是 <c>/admin/api/transfer/export</c> 这个代理端点，不能直接指向
    /// <c>/api/UiDataTransfer/ExportFile</c>：浏览器里的 Cookie 身份只对 <c>/admin/**</c> 生效，
    /// <c>/api/**</c> 只认 Bearer 令牌，直接跳转过去只会拿到 401。
    /// 另外要把「界面上当前能看到的这批数据」的条件一起带上，导出才和界面一致：
    /// 固定筛选（左右结构的选中节点、上下结构的选中主表行）、下拉筛选（状态/类型）、
    /// 关键字搜索、表头排序，以及当前网格的实体名（决定条件筛主表还是子表）。
    /// 不带这些条件的话，导出永远是整张表——还会把别的字典的数据混进来。
    /// </remarks>
    private Task ExportAsync()
    {
        if (string.IsNullOrWhiteSpace(EffectiveTransferCode))
        {
            return Task.CompletedTask;
        }

        var parts = new List<string>();

        if (FixedFilters is not null)
        {
            parts.AddRange(FixedFilters
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .Select(x => EncodeFixedFilter(x.Key, x.Value)));
        }

        // 下拉筛选（状态、类型……）：界面筛了什么，导出就只能出什么
        parts.AddRange(_enumFilters
            .Where(x => !string.IsNullOrWhiteSpace(x.Value))
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => $"{x.Key}=eq:{Uri.EscapeDataString(x.Value)}"));

        // 关键字搜索：列表接口用的是 Like，这里保持同样的语义
        if (!string.IsNullOrWhiteSpace(SearchField) && !string.IsNullOrWhiteSpace(_keyword))
        {
            parts.Add($"{SearchField}=like:{Uri.EscapeDataString(_keyword.Trim())}");
        }

        var filterPart = parts.Count == 0
            ? string.Empty
            : "&filters=" + Uri.EscapeDataString(string.Join(";", parts));

        // 实体名：数据字典的主表是字典类型、子表是字典项，两张表都有 code/name，
        // 不带这一项后端就只能按列名猜，关键字会被套到错误的表上。
        var scopePart = string.IsNullOrWhiteSpace(Entity)
            ? string.Empty
            : "&scope=" + Uri.EscapeDataString(Entity!);

        var sortPart = string.Empty;
        if (AllowSort && !string.IsNullOrWhiteSpace(_sortField))
        {
            sortPart = "&sortField=" + Uri.EscapeDataString(_sortField!)
                + "&sortDesc=" + (_sortDesc ? "true" : "false");
        }

        Navigation.NavigateTo(
            $"/admin/api/transfer/export?code={Uri.EscapeDataString(EffectiveTransferCode!)}&title={Uri.EscapeDataString(TransferFileTitle)}{scopePart}{filterPart}{sortPart}",
            forceLoad: true);
        return Task.CompletedTask;
    }

    /// <summary>选文件并上传：上传与解析都在浏览器端 fetch 完成（服务端组件拿不到 multipart 流）</summary>
    private async Task ImportAsync()
    {
        if (string.IsNullOrWhiteSpace(EffectiveTransferCode) || _transferBusy)
        {
            return;
        }

        _transferBusy = true;
        _error = string.Empty;
        StateHasChanged();

        try
        {
            // 用户在文件选择框里点“取消”时 JS 会 resolve(null)；万一脚本卡住（Promise 永不返回），
            // 这里再兜一道超时，按钮不会永远停在“导入中…（无法点击）”。
            using var pickTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var json = await JS.InvokeAsync<string?>("bcTransfer.importFile", pickTimeout.Token, EffectiveTransferCode);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var result = JsonSerializer.Deserialize<ImportResult>(json, PrefJson);
            if (result is null)
            {
                return;
            }

            if (result.Succeeded)
            {
                if (result.MasterRows == 0 && result.DetailRows == 0)
                {
                    // 空模板（只有表头）导入时后端其实“成功”了，但一行都没加——
                    // 不单独提示的话用户会以为按钮坏了。
                    Toast.Danger("导入失败：文件里没有数据行（只有表头？请在表头下面填数据后再导入）。");
                    return;
                }

                // 先刷新列表，再通知父组件，最后写提示：顺序反了会被随后的 StateHasChanged/加载覆盖掉
                // 导入也是写操作：等 200ms 让服务端把这次的增量提交完，再查列表
                await DelayRefreshAsync();
                await LoadAsync();
                // 导入也会新增/改数据（比如导入字典项时新建了字典类型），必须走和保存/删除一样的
                // 变更回调：左右结构要靠它重拉左侧树，主子结构要靠它刷新子表。少了这一句，
                // 导入后界面上就是“类型没更新、子表还是旧数据”。
                await AfterChanged.InvokeAsync();
                Toast.Success($"导入完成：主表 {result.MasterRows} 行、子表 {result.DetailRows} 行；新增 {result.Inserted}、更新 {result.Updated}、跳过 {result.Skipped}。");
            }
            else
            {
                Toast.Danger("导入失败：" + string.Join("；", result.Errors.Take(8)) + (result.Errors.Count > 8 ? $"（共 {result.Errors.Count} 条错误）" : string.Empty));
            }
        }
        catch (OperationCanceledException)
        {
            // 超时兜底：告诉用户这次没导入成功，而不是留在“导入中…”
            Toast.Danger("导入已取消：等待选择文件超时，请重新点击「导入」。");
        }
        catch (Exception ex)
        {
            Toast.Danger("导入失败：" + ex.Message);
        }
        finally
        {
            _transferBusy = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// 外部触发重新查询：页面上的行内操作做完后调它（例如在线用户「强制下线」之后要刷新列表），
    /// 组件自己不用知道是谁在驱动它。同样先等 RefreshDelayMs，让服务端先看到这次的写入。
    /// </summary>
    public async Task RefreshAsync()
    {
        await DelayRefreshAsync();
        await InvokeAsync(ReloadAsync);
    }

    /// <summary>写操作后的刷新间隔：先让服务端读接口看到刚提交的数据，再查一次列表</summary>
    private static Task DelayRefreshAsync() => Task.Delay(RefreshDelayMs);

    private async Task ReloadAsync()
    {
        await LoadAsync();
    }

    private async Task SearchAsync()
    {
        _pageIndex = 1;
        await LoadAsync();
    }

    private async Task ClearSearchAsync()
    {
        _keyword = null;
        await SearchAsync();
    }

    private async Task OnKeywordKeyUp(KeyboardEventArgs args)
    {
        if (string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase))
        {
            await SearchAsync();
        }
    }

    private async Task PrevPageAsync()
    {
        if (_pageIndex <= 1)
        {
            return;
        }

        _pageIndex--;
        await LoadAsync();
    }

    private async Task NextPageAsync()
    {
        if (_pageIndex >= Math.Max(1, _totalPages))
        {
            return;
        }

        _pageIndex++;
        await LoadAsync();
    }

    /// <summary>
    /// 页码跳转：解析输入框里的页码并夹紧到 1..总页数，然后加载该页。
    /// 空值/非数字/≤0 一律回填当前页且不发请求；超出总页数跳到最后一页；
    /// 目标页与当前页相同则直接返回（不重复请求）。
    /// </summary>
    private async Task GotoPageAsync()
    {
        var total = Math.Max(1, _totalPages);
        var raw = _jumpText?.Trim();
        if (string.IsNullOrEmpty(raw) || !int.TryParse(raw, out var target))
        {
            _jumpText = _pageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return;
        }

        target = Math.Clamp(target, 1, total);
        _jumpText = target.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (target == _pageIndex)
        {
            return;
        }

        _pageIndex = target;
        await LoadAsync();

        // 兜底：本地缓存的 _totalPages 比服务端新算出来的大（数据被别人删了、筛选刚变），
        // 目标页可能已经不存在，此时退回新的最后一页，避免停在一张空表上
        if (_totalPages > 0 && _pageIndex > _totalPages)
        {
            _pageIndex = _totalPages;
            await LoadAsync();
        }
    }

    /// <summary>跳转输入框的回车键：等价于点「跳转」</summary>
    private async Task OnJumpKeyDownAsync(KeyboardEventArgs args)
    {
        if (string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase)
            || string.Equals(args.Key, "NumpadEnter", StringComparison.OrdinalIgnoreCase))
        {
            await GotoPageAsync();
        }
    }

    #region 垃圾站（恢复软删除数据）

    /// <summary>服务端开关（SYS_CONFIG: sys.recycle）是否打开：关闭时连按钮都不显示</summary>
    private bool _recycleEnabled;

    private bool _recycleOpen;
    private bool _recycleLoading;
    private bool _recycleBusy;

    /// <summary>正在执行的操作（restore / purge）：只有它对应的按钮显示「处理中…」</summary>
    private string _recycleBusyAction = string.Empty;

    private string? _recycleError;
    private string _recycleKeyword = string.Empty;
    private List<UiRecycleRowDto> _recycleRows = [];

    /// <summary>可选的每页条数（与服务端 MaxPageSize=50 对齐）</summary>
    private static readonly int[] RecyclePageSizeOptions = [10, 20, 50];

    /// <summary>当前页码（从 1 开始，服务端会夹到 1..总页数后回填）</summary>
    private int _recyclePageIndex = 1;

    /// <summary>每页条数</summary>
    private int _recyclePageSize = 10;

    /// <summary>当前筛选条件下的总条数</summary>
    private int _recycleTotal;

    /// <summary>总页数（至少 1）</summary>
    private int _recycleTotalPages = 1;

    /// <summary>是否被扫描上限（2000 条）截断</summary>
    private bool _recycleTruncated;

    /// <summary>页码输入框（跳转用，与网格的 _jumpText 同义）</summary>
    private string _recycleJumpText = "1";

    /// <summary>当前勾选的主键（只保存 id，刷新列表后按 id 对齐）</summary>
    private readonly HashSet<decimal> _recycleSelected = [];

    private bool _recycleAllChecked => _recycleRows.Count > 0 && _recycleSelected.Count >= _recycleRows.Count;

    /// <summary>查一次开关：只是决定「刷新」右边那个按钮显不显示，失败就当没开</summary>
    private async Task LoadRecycleStatusAsync()
    {
        if (!AllowRecycle || !_canRecycle)
        {
            // 非超管连开关都不问：Status 接口对普通角色是 403，多打一次只会多一条失败日志
            _recycleEnabled = false;
            return;
        }

        try
        {
            var result = await Api.PostAsync<UiRecycleStatusOutDto>("/api/UiRecycle/Status", new Dictionary<string, object?>());
            _recycleEnabled = result.Succeeded && result.Data?.Enabled == true;
        }
        catch
        {
            // 没权限 / 宿主没接：静默不显示，别影响网格本身
            _recycleEnabled = false;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task OpenRecycleAsync()
    {
        _recycleOpen = true;
        _recycleError = null;
        _recycleKeyword = string.Empty;
        _recycleSelected.Clear();
        _recyclePageIndex = 1;
        _recycleJumpText = "1";
        await LoadRecycleAsync();
    }

    private void CloseRecycle()
    {
        _recycleOpen = false;
        _recycleBusy = false;
    }

    /// <summary>
    /// 读已删除数据：实体名直接取网格的 Entity 参数，服务端按登录身份算租户范围。
    /// 列表按页返回（固定高度 + 分页条），翻页/刷新都走这里；期间不清空旧行，避免弹窗高度抖动。
    /// </summary>
    private async Task LoadRecycleAsync()
    {
        _recycleLoading = true;
        _recycleError = null;

        try
        {
            var result = await Api.PostAsync<UiRecycleListOutDto>("/api/UiRecycle/List", new Dictionary<string, object?>
            {
                ["entity"] = Entity,
                ["keyword"] = _recycleKeyword,
                ["pageIndex"] = _recyclePageIndex,
                ["pageSize"] = _recyclePageSize
            });

            if (result.Succeeded && result.Data is not null)
            {
                if (!result.Data.Enabled)
                {
                    _recycleError = "垃圾站未开启，请先到「系统配置」打开开关。";
                    ResetRecyclePage(clearRows: true);
                }
                else
                {
                    _recycleRows = result.Data.Items ?? [];
                    _recycleTotal = result.Data.Total;
                    _recycleTotalPages = Math.Max(1, result.Data.TotalPages);
                    // 服务端会把越界页码夹回有效范围（例如删完最后一页的行），这里以服务端为准
                    _recyclePageIndex = Math.Max(1, result.Data.PageIndex);
                    _recyclePageSize = result.Data.PageSize <= 0 ? _recyclePageSize : result.Data.PageSize;
                    _recycleTruncated = result.Data.Truncated;
                    _recycleJumpText = _recyclePageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            else
            {
                ResetRecyclePage(clearRows: true);
                _recycleError = "读取失败：" + result.Message;
            }
        }
        catch (Exception ex)
        {
            ResetRecyclePage(clearRows: true);
            _recycleError = "读取失败：" + ex.Message;
        }
        finally
        {
            _recycleLoading = false;
        }

        // 刷新后把已经不存在的勾选清掉（别人可能刚恢复过，或者翻到了别的页）
        var alive = _recycleRows.Select(x => x.Id).ToHashSet();
        _recycleSelected.RemoveWhere(id => !alive.Contains(id));
        StateHasChanged();
    }

    /// <summary>清空分页状态（开关没开 / 读取失败时用，避免残留上一页的页码）</summary>
    private void ResetRecyclePage(bool clearRows)
    {
        if (clearRows)
        {
            _recycleRows = [];
        }

        _recycleTotal = 0;
        _recycleTotalPages = 1;
        _recyclePageIndex = 1;
        _recycleJumpText = "1";
        _recycleTruncated = false;
    }

    private Task RecyclePrevPageAsync()
    {
        return GoRecyclePageAsync(_recyclePageIndex - 1);
    }

    private Task RecycleNextPageAsync()
    {
        return GoRecyclePageAsync(_recyclePageIndex + 1);
    }

    private async Task OnRecycleJumpKeyDown(KeyboardEventArgs args)
    {
        if (!string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(args.Key, "NumpadEnter", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await RecycleGotoPageAsync();
    }

    private Task RecycleGotoPageAsync()
    {
        var target = int.TryParse(_recycleJumpText, out var page) ? page : _recyclePageIndex;
        return GoRecyclePageAsync(target);
    }

    private async Task OnRecyclePageSizeChangedAsync(ChangeEventArgs args)
    {
        _recyclePageSize = int.TryParse(args.Value?.ToString(), out var size) && size > 0 ? size : 10;
        _recyclePageIndex = 1;
        _recycleJumpText = "1";
        await LoadRecycleAsync();
    }

    /// <summary>翻到指定页：越界先夹到 1..总页数，再按服务端返回的页码为准</summary>
    private async Task GoRecyclePageAsync(int pageIndex)
    {
        var target = Math.Clamp(pageIndex, 1, Math.Max(1, _recycleTotalPages));
        if (target == _recyclePageIndex && !_recycleLoading)
        {
            // 页码没变也要刷新一次（用户就是想重新读一遍当前页）
            await LoadRecycleAsync();
            return;
        }

        _recyclePageIndex = target;
        _recycleJumpText = target.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await LoadRecycleAsync();
    }

    private void ToggleRecycleRow(decimal id)
    {
        if (!_recycleSelected.Remove(id))
        {
            _recycleSelected.Add(id);
        }
    }

    private void OnRecycleAllChanged(ChangeEventArgs args)
    {
        var check = args.Value is bool flag ? flag : _recycleSelected.Count < _recycleRows.Count;
        _recycleSelected.Clear();
        if (check)
        {
            foreach (var row in _recycleRows)
            {
                _recycleSelected.Add(row.Id);
            }
        }
    }

    private async Task OnRecycleKeywordKeyUp(KeyboardEventArgs args)
    {
        if (!string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(args.Key, "NumpadEnter", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 关键字变了要从第一页看起，否则会停在「第 3 / 1 页」这种越界状态
        _recyclePageIndex = 1;
        _recycleJumpText = "1";
        await LoadRecycleAsync();
    }

    /// <summary>恢复选中的行：成功后关弹窗并刷新列表（恢复出来的行会重新出现在网格里）</summary>
    private async Task RestoreRecycleAsync()
    {
        if (_recycleSelected.Count == 0 || _recycleBusy)
        {
            return;
        }

        _recycleBusy = true;
        _recycleBusyAction = "restore";
        _recycleError = null;

        try
        {
            var result = await Api.PostAsync<UiRecycleRestoreOutDto>("/api/UiRecycle/Restore", new Dictionary<string, object?>
            {
                ["entity"] = Entity,
                ["ids"] = _recycleSelected.ToList()
            });

            if (!result.Succeeded || result.Data is null)
            {
                _recycleError = "恢复失败：" + result.Message;
                return;
            }

            var restored = result.Data.Restored;
            if (restored > 0)
            {
                Toast.Success($"已恢复 {restored} 条数据");
            }

            if (result.Data.Failed > 0)
            {
                // 失败多半是唯一索引被活动数据占着（例如同编码的行还在），逐条说明，别让用户猜
                Toast.Danger($"有 {result.Data.Failed} 条没恢复成功");
                _recycleError = string.Join("；", result.Data.Messages.Take(5));
                _recycleSelected.Clear();
                await LoadRecycleAsync();
                return;
            }

            _recycleOpen = false;
            _recycleSelected.Clear();
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            _recycleError = "恢复失败：" + ex.Message;
        }
        finally
        {
            _recycleBusy = false;
            _recycleBusyAction = string.Empty;
        }
    }

    /// <summary>永久删除选中的行：物理删除，删掉之后垃圾站和网格里都不会再有（要二次确认）</summary>
    private async Task PurgeRecycleAsync()
    {
        if (_recycleSelected.Count == 0 || _recycleBusy)
        {
            return;
        }

        var confirmed = await Confirm.AskAsync(new UiConfirmRequest
        {
            Title = "永久删除确认",
            Message = $"将永久删除选中的 {_recycleSelected.Count} 条数据，删除后无法恢复、垃圾站里也不会再出现。确定继续吗？",
            ConfirmText = "永久删除",
            Danger = true
        });

        if (!confirmed)
        {
            return;
        }

        _recycleBusy = true;
        _recycleBusyAction = "purge";
        _recycleError = null;

        try
        {
            var result = await Api.PostAsync<UiRecyclePurgeOutDto>("/api/UiRecycle/Purge", new Dictionary<string, object?>
            {
                ["entity"] = Entity,
                ["ids"] = _recycleSelected.ToList()
            });

            if (!result.Succeeded || result.Data is null)
            {
                _recycleError = "永久删除失败：" + result.Message;
                return;
            }

            if (result.Data.Purged > 0)
            {
                Toast.Success($"已永久删除 {result.Data.Purged} 条数据");
            }

            if (result.Data.Failed > 0)
            {
                Toast.Danger($"有 {result.Data.Failed} 条没删掉");
                _recycleError = string.Join("；", result.Data.Messages.Take(5));
            }

            _recycleSelected.Clear();
            await LoadRecycleAsync();
        }
        catch (Exception ex)
        {
            _recycleError = "永久删除失败：" + ex.Message;
        }
        finally
        {
            _recycleBusy = false;
            _recycleBusyAction = string.Empty;
        }
    }

    #endregion
}
