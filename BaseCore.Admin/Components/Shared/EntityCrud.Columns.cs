// EntityCrud（partial）：列与字段元数据（BuildFields/Enrich/LoadMeta、列偏好与列宽、列显隐/顺序/标题、排序、拖动列宽与表格布局）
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
    /// <summary>
    /// 构建表格列与表单字段：先用页面规格，再用实体元数据补类型（枚举→下拉、bool→开关）与长度上限。
    /// </summary>
    private void BuildFields()
    {
        // 查询列映射先解析：后面的字段表/查询行都按这个把「列名」翻译成「别名.真实列名」
        ParseQueryColumns();

        if (_labels.Count == 0)
        {
            foreach (var spec in LabelSpecs)
            {
                var index = spec.IndexOf('=');
                if (index <= 0)
                {
                    continue;
                }

                _labels[spec[..index].Trim()] = spec[(index + 1)..].Trim();
            }
        }

        _fields.Clear();
        _formFields.Clear();
        _fieldCatalog.Clear();

        foreach (var spec in Fields)
        {
            var field = UiFieldCatalog.Parse(spec);
            // 页面显式写出来的列一律显示：像 createdTime / operatedTime 这类“内部列”，
            // 页面既然声明了就说明要展示（生成时间、操作时间），不能因为通用黑名单被静默丢掉。
            // 真正要隐藏的列走 Hidden 参数（如用户页的 password / salt）。
            if (field is not null
                && !Hidden.Any(x => string.Equals(x, field.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _fieldCatalog.Add(Enrich(field));
            }
        }

        // 联表字段（JoinFields）：接口用 JOIN 带出来的列，不在实体表里，实体元数据也查不到。
        // 它们**默认不显示**（用户要在列设置里勾选），所以只进 _fieldCatalog，不在这里直接进 _fields。
        _joinFieldNames.Clear();
        foreach (var spec in JoinFields)
        {
            var joinField = UiFieldCatalog.Parse(spec);
            if (joinField is null
                || Hidden.Any(x => string.Equals(x, joinField.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _joinFieldNames.Add(joinField.Name);
            if (_fieldCatalog.All(x => !string.Equals(x.Name, joinField.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _fieldCatalog.Add(Enrich(joinField));
            }
        }

        foreach (var spec in FormFields ?? Fields)
        {
            var field = UiFieldCatalog.Parse(spec);
            // 表单默认排除公共审计列；但页面显式写出来的列一律保留
            // （例如菜单/组织的父级 mstId、密码 password 都在“内部列”名单里）。
            if (field is not null && (IsDeclaredIn(spec, FormFields) || !UiFieldCatalog.IsInternal(field.Name)))
            {
                _formFields.Add(Enrich(field));
            }
        }

        ApplyColumnPrefs();
    }

    /// <summary>
    /// 解析 <see cref="QueryColumns"/>：<c>列名=别名.列名</c>（多列用逗号/分号分隔）。
    /// </summary>
    /// <remarks>
    /// 只登记"查询目标"，不参与显示：表格列键必须保持接口返回的 JSON 字段名（Cell 按它取值），
    /// 服务端动态条件却只认 SQL 列名，两边对不上时用这里搭桥。写错的段直接忽略（回落到原名、不带别名）。
    /// </remarks>
    private void ParseQueryColumns()
    {
        _queryColumns.Clear();

        if (string.IsNullOrWhiteSpace(QueryColumns))
        {
            return;
        }

        var specs = QueryColumns!.Split(
            new[] { ',', ';', '\n' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var spec in specs)
        {
            var index = spec.IndexOf('=');
            if (index <= 0 || index == spec.Length - 1)
            {
                continue;
            }

            var name = spec[..index].Trim();
            var target = spec[(index + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            // 取最后一个点：这里只认"别名.列名"一层
            var dot = target.LastIndexOf('.');
            var tableAs = dot > 0 ? target[..dot].Trim() : string.Empty;
            var field = dot > 0 ? target[(dot + 1)..].Trim() : target;

            if (string.IsNullOrWhiteSpace(field))
            {
                continue;
            }

            _queryColumns[name] = (tableAs, field);
        }
    }

    /// <summary>
    /// 把页面列名翻译成接口条件里的「字段名 + 表别名」。优先级：
    /// ①用户/默认在列设置里填的「查询字段」（<see cref="UiColumnPreference.QueryField"/>，写 <c>别名.列名</c>）；
    /// ②页面声明的 <see cref="QueryColumns"/>；
    /// ③列名本身、不带别名（单表就是这样）。
    /// 填错由服务端白名单兜底报 400，这里不做语法猜测。
    /// </summary>
    private (string Field, string? TableAs) QueryFieldOf(string name)
    {
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        var raw = pref?.QueryField;
        if (string.IsNullOrWhiteSpace(raw) && _queryColumns.TryGetValue(name, out var target))
        {
            raw = string.IsNullOrWhiteSpace(target.TableAs) ? target.Field : $"{target.TableAs}.{target.Field}";
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return (name, null);
        }

        var text = raw.Trim();
        var dot = text.LastIndexOf('.');
        if (dot <= 0 || dot == text.Length - 1)
        {
            return (text, null);
        }

        var field = text[(dot + 1)..].Trim();
        return string.IsNullOrWhiteSpace(field)
            ? (name, null)
            : (field, text[..dot].Trim());
    }

    /// <summary>列设置里「查询字段」输入框的当前值（用户/默认填过的原样显示）</summary>
    private string QueryFieldValueOf(string name)
        => _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase))?.QueryField ?? string.Empty;

    /// <summary>「查询字段」输入框的占位提示：先给页面声明的默认（如 <c>t.Name</c>），没有就用列名</summary>
    private string QueryFieldPlaceholderOf(string name)
        => _queryColumns.TryGetValue(name, out var target)
            ? (string.IsNullOrWhiteSpace(target.TableAs) ? target.Field : $"{target.TableAs}.{target.Field}")
            : name;

    /// <summary>改这一列的查询字段（空 = 用列名本身）；存进列偏好，下一次查询/排序就按它走</summary>
    private async Task SetColumnQueryFieldAsync(string name, object? value)
    {
        var text = value?.ToString()?.Trim();
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is null)
        {
            return;
        }

        pref.QueryField = string.IsNullOrWhiteSpace(text) ? null : text;
        SyncColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 用实体元数据补强字段定义：页面没写类型的列自动用上枚举下拉 / 布尔开关 / 数字 / 日期控件，
    /// 枚举选项直接来自后端反射，接口新增枚举值界面自动跟着变。
    /// </summary>
    private UiFieldDefinition Enrich(UiFieldDefinition field)
    {
        if (!_meta.TryGetValue(field.Name, out var meta))
        {
            return field;
        }

        var kind = field.Kind;
        if (string.Equals(kind, "text", StringComparison.OrdinalIgnoreCase))
        {
            kind = meta.Kind;
        }

        if (string.Equals(kind, "bool", StringComparison.OrdinalIgnoreCase))
        {
            kind = "switch";
        }

        var options = field.Options.Count > 0
            ? field.Options
            : meta.Options.Select(x => new KeyValuePair<string, string>(x.Value, x.Text)).ToArray();

        var title = field.Title;
        if (string.IsNullOrWhiteSpace(title) || string.Equals(title, field.Name, StringComparison.OrdinalIgnoreCase))
        {
            title = string.IsNullOrWhiteSpace(meta.Title) ? field.Title : meta.Title;
        }

        return new UiFieldDefinition
        {
            Name = field.Name,
            Title = title,
            Kind = kind,
            Required = field.Required || meta.Required,
            // 仅编辑可见的标记必须原样带过来，否则重新按元数据装配后会丢（新增用户又会出现密码框）
            EditOnly = field.EditOnly,
            // 数据字典编码也要带过来，否则按元数据重装后「状态用字典项」的绑定会丢
            DictType = field.DictType,
            // 显示条件（第 9 段 show:）与新增默认值（第 10 段 def:）同样必须原样带过来：
            // 这两个属性不参与元数据推导，一旦漏掉就等于页面白写了——表现是「记录操作日志」
            // 在页签上也冒出来、物料计量单位/等级的新增默认值不生效。
            ShowWhenField = field.ShowWhenField,
            ShowWhenValues = field.ShowWhenValues,
            DefaultValue = field.DefaultValue,
            Options = options,
            Source = field.Source,
            MaxLength = field.MaxLength > 0 ? field.MaxLength : meta.MaxLength
        };
    }

    /// <summary>取实体字段元数据（按实体名缓存，切换页签不重复请求）</summary>
    private async Task LoadMetaAsync()
    {
        if (_metaLoaded)
        {
            return;
        }

        _metaLoaded = true;
        if (string.IsNullOrWhiteSpace(Entity))
        {
            return;
        }

        if (MetaCache.TryGetValue(Entity!, out var cached))
        {
            foreach (var pair in cached)
            {
                _meta[pair.Key] = pair.Value;
            }

            BuildFields();
            return;
        }

        var result = await Api.PostAsync<List<UiFieldMeta>>("/api/Ui/Fields", new Dictionary<string, object?> { ["entity"] = Entity });
        if (!result.Succeeded || result.Data is null)
        {
            return;
        }

        var cache = new Dictionary<string, UiFieldMeta>(StringComparer.OrdinalIgnoreCase);
        foreach (var meta in result.Data)
        {
            var name = ToCamel(meta.Name);
            _meta[name] = meta;
            cache[name] = meta;
        }

        MetaCache[Entity!] = cache;
        BuildFields();
    }

    private static string ToCamel(string name)
        => string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// 表格容器高度：单表给固定可视高度（避免超出界面、也避免下面大片空白），
    /// 主子结构由父组件传 TableHeight="50%" 之类，让上下两块各占一半。
    /// </summary>
    private string TableWrapStyle => string.IsNullOrWhiteSpace(TableHeight) ? string.Empty : $"height:{TableHeight};max-height:{TableHeight}";

    /// <summary>读取当前登录用户在该页面的列偏好与默认排序</summary>
    /// <param name="force">
    /// true = 忽略「这次会话已经读过」的缓存，重新向服务端要一次。
    /// 列设置每次打开都用 true：偏好可能在别的标签页 / 别的设备 / 管理员「一键下发」里改过，
    /// 拿内存里上一次的旧值渲染，用户会以为「我改的没生效」或「别人改的没同步」。
    /// </param>
    private async Task LoadPrefsAsync(bool force = false)
    {
        if (_prefsLoaded && !force)
        {
            return;
        }

        _prefsLoaded = true;
        if (!AllowColumnSettings && !AllowSort && !AllowPageSize)
        {
            return;
        }

        var result = await Api.PostAsync<UiGridPrefData>("/api/UiGrid/Pref", new Dictionary<string, object?> { ["pageKey"] = PrefKey });
        if (!result.Succeeded || result.Data is null)
        {
            return;
        }

        _hasGridDefault = result.Data.HasDefault;
        if (!result.Data.Found)
        {
            // 服务端这一页一条偏好都没有（用户没存过、管理员也没设默认）：
            // 清掉内存里的旧列设置，界面回到「按页面声明重建」的初始状态。
            // 不清的话重新打开列设置还显示上一次的输入值，看起来像存下来了。
            _columnPrefs.Clear();
            _widths.Clear();
            _sortField = null;
            _sortDesc = true;
            _userPageSize = null;
            _filterRowVisible = true;
            return;
        }

        ApplyPrefs(result.Data);
    }

    /// <summary>
    /// 把一份偏好数据（用户的，或回落到管理员默认的）套到当前网格上。
    /// 「恢复默认 / 恢复出厂」也走这里：先清空再按数据重建，列宽、列名、手动列才不会残留上一套。
    /// </summary>
    private void ApplyPrefs(UiGridPrefData data)
    {
        _columnPrefs.Clear();
        _widths.Clear();
        _usingGridDefault = data.IsDefault;

        if (!string.IsNullOrWhiteSpace(data.ColumnsJson))
        {
            try
            {
                var prefs = JsonSerializer.Deserialize<List<UiColumnPreference>>(data.ColumnsJson!, PrefJson);
                if (prefs is not null)
                {
                    _columnPrefs.AddRange(prefs);
                }
            }
            catch (JsonException)
            {
                // 偏好数据坏了就当没有，别让页面打不开
            }
        }

        _sortField = data.SortField;
        _sortDesc = data.SortDesc;
        _userPageSize = data.PageSize > 0 ? data.PageSize : null;
        _filterRowVisible = data.ShowFilterRow ?? true;
        BuildFields();

        // 列被清掉（恢复出厂、或默认里没有手动列）后，查询行里残留的旧条件要一起丢掉，
        // 否则会拿一个已经不存在的列名去查接口。
        var known = new HashSet<string>(_allFields.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var key in _columnFilters.Keys.Where(k => !known.Contains(k)).ToList())
        {
            _columnFilters.Remove(key);
        }
        foreach (var key in _columnFilterTo.Keys.Where(k => !known.Contains(k)).ToList())
        {
            _columnFilterTo.Remove(key);
        }

        // 时间列在列设置里选了「快捷范围」的（默认「无」），打开页面就按这个范围预置查询条件
        ApplyDefaultQuickRanges();
    }

    /// <summary>保存列偏好与默认排序（失败只提示，不影响当前操作）</summary>
    private async Task SavePrefsAsync()
    {
        if (!AllowColumnSettings && !AllowSort && !AllowPageSize)
        {
            return;
        }

        var payload = new Dictionary<string, object?>
        {
            ["pageKey"] = PrefKey,
            ["columnsJson"] = JsonSerializer.Serialize(_columnPrefs, PrefJson),
            ["sortField"] = _sortField,
            ["sortDesc"] = _sortDesc,
            ["pageSize"] = _userPageSize ?? 0,
            ["showFilterRow"] = _filterRowVisible
        };

        try
        {
            await Api.PostAsync<bool>("/api/UiGrid/SavePref", payload);
        }
        catch (Exception ex)
        {
            Toast.Danger("列设置保存失败：" + ex.Message);
        }
    }

    /// <summary>偏好存哪个页面：默认按控制器名（同一实体在不同区域是两套列，互不覆盖）</summary>
    private string PrefKey => !string.IsNullOrWhiteSpace(PageKey) ? PageKey! : Controller;

    /// <summary>把当前全量列 + 显隐 + 列宽 + 自定义列名落成完整偏好列表（顺序沿用 _allFields）</summary>
    private void SyncColumnPrefs()
    {
        var ordered = new List<UiColumnPreference>();
        var nextOrder = 0;

        foreach (var field in _allFields)
        {
            var existing = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, field.Name, StringComparison.OrdinalIgnoreCase));
            ordered.Add(new UiColumnPreference
            {
                Field = field.Name,
                Visible = IsColumnVisible(field.Name),
                Order = nextOrder++,
                Width = WidthOf(field.Name),
                Title = existing?.Title,
                // 查询行开关与时间列的查询方式也是偏好，重排/改名时必须原样带过去，不能回默认
                Filter = existing?.Filter ?? true,
                DateMode = existing?.DateMode,
                // 日期/时间显示格式与「编号规则」绑定也是列偏好，任何一次重排/改宽/改显隐都不能把它们弄丢
                DateFormat = existing?.DateFormat,
                NumberRule = existing?.NumberRule,
                // 联表字段标记：元数据里没有这列，刷新时必须靠它重建（否则手输加的同名列会消失）
                Join = IsJoinField(field.Name),
                // 「查询字段」（别名.列名）也是列偏好：重排/改宽/改显隐都不能把它清掉，
                // 联表页面的条件与排序全靠它把列名翻成 SQL 列
                QueryField = existing?.QueryField,
                // 是否“手动添加的列”：带上这个标记，刷新后 ApplyColumnPrefs 才知道要按偏好重建实体字段
                Added = existing?.Added ?? false
            });
        }

        _columnPrefs.Clear();
        _columnPrefs.AddRange(ordered);
    }

    /// <summary>
    /// 按偏好重排/过滤列。全量清单来自 <see cref="_fieldCatalog"/>（不受显隐影响），
    /// 所以隐藏的列仍然留在 <see cref="_allFields"/> 里、还能在列设置里勾回来；
    /// 偏好里没有的新列追加到末尾，避免升级后凭空消失。
    /// </summary>
    private void ApplyColumnPrefs()
    {
        // 手动添加的列不存在于页面声明的字段里，必须先按偏好 + 实体元数据把它们装回 _fieldCatalog，
        // 否则下面的匹配会跳过它们（表现就是“加了列、刷新后又没了”）。
        MaterializeManualColumns();

        var ordered = new List<UiFieldDefinition>();
        var visible = new List<UiFieldDefinition>();

        foreach (var pref in _columnPrefs.OrderBy(x => x.Order))
        {
            var field = _fieldCatalog.FirstOrDefault(f => string.Equals(f.Name, pref.Field, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                continue;
            }

            if (pref.Width > 0)
            {
                _widths[field.Name] = pref.Width;
            }

            ordered.Add(field);
            if (pref.Visible)
            {
                visible.Add(field);
            }
        }

        foreach (var field in _fieldCatalog)
        {
            if (_columnPrefs.Any(p => string.Equals(p.Field, field.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            ordered.Add(field);
            // 联表字段是“可选列”：用户没勾过就不自动摊进表格（否则联表查询一打开就多出一堆列）
            if (!IsJoinField(field.Name))
            {
                visible.Add(field);
            }
        }

        _allFields.Clear();
        _allFields.AddRange(ordered);
        _fields.Clear();
        _fields.AddRange(visible);
    }

    /// <summary>是否是接口额外返回的联表字段（由 <see cref="JoinFields"/> 声明）</summary>
    private bool IsJoinField(string name) => _joinFieldNames.Contains(name);

    /// <summary>列的显示名称：用户改过就用改过的，否则用页面声明的标题</summary>
    private string TitleOf(UiFieldDefinition field)
        => _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, field.Name, StringComparison.OrdinalIgnoreCase))?.Title is { Length: > 0 } custom
            ? custom
            : field.Title;

    /// <summary>
    /// 「页面没声明的字段」的显示名（详情弹窗、按首行数据自动生成的表单用）：
    /// 实体列的注释优先，其次内置中文表，最后才退回字段名。
    /// </summary>
    /// <remarks>
    /// 实体里每个列都有 <c>[SugarColumn(ColumnDescription = "…")]</c>，<c>/api/Ui/Fields</c> 已经把它当
    /// <see cref="UiFieldMeta.Title"/> 下发（列设置里「手动添加字段」下拉用的就是它）。详情弹窗原先只查内置表
    /// <see cref="UiFieldCatalog.TitleOf"/>，接口多返回一列就冒 camelCase——租户详情的 dbType / isSystem /
    /// isPermanent / contactEmail 就是这么来的。内置表只作为元数据拿不到（页面没传 <c>Entity</c>、实体找不到）时的兜底。
    /// </remarks>
    private string MetaTitleOf(string name)
    {
        if (_meta.TryGetValue(name, out var meta) && !string.IsNullOrWhiteSpace(meta.Title))
        {
            return PlainLabel(meta.Title);
        }

        return UiFieldCatalog.TitleOf(name);
    }

    /// <summary>
    /// 列注释里常把枚举取值写在冒号后面（<c>状态: 0-待审核 1-启用…</c>），当显示名用时只取冒号前那一段；
    /// 没有枚举说明的原样返回，括号里的补充说明（如「数据库连接串(密文)」）也不动。
    /// </summary>
    private static string PlainLabel(string title)
    {
        var text = title.Trim();
        var index = text.IndexOfAny(new[] { ':', '：' });
        if (index > 0)
        {
            var head = text[..index].Trim();
            if (head.Length > 0 && text[index..].Any(char.IsDigit))
            {
                return head;
            }
        }

        return text;
    }

    private int WidthOf(string name) => _widths.TryGetValue(name, out var width) ? width : 0;

    /// <summary>普通列未设置宽度时的默认值（px）</summary>
    private const int DefaultColumnWidth = 100;

    /// <summary>
    /// 时间列未设置宽度时的默认值（px）：既要完整放下 yyyy-MM-dd HH:mm:ss，
    /// 又要让表头查询行的「按日期范围」（两个日期框 + ~）不把日期挤成 2026-11-…，
    /// 2026-11-25 起由 160 提到 200（日期列默认按范围查询，见 EntityCrud.Filters.cs 的 DateModeOf）。
    /// </summary>
    private const int DateColumnDefaultWidth = 200;

    /// <summary>
    /// 该列没手工设宽度时用的默认宽度：时间列 200px，其余 100px。
    /// 只看页面声明的 Kind（date/datetime），已保存的宽度优先，不受这里影响。
    /// </summary>
    private int DefaultWidthOf(string name)
    {
        var field = _allFields.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return field is not null && IsDateColumn(field) ? DateColumnDefaultWidth : DefaultColumnWidth;
    }

    /// <summary>列设置里宽度输入框的占位提示：自动(160) / 自动(100)</summary>
    private string WidthPlaceholder(string name) => $"自动({DefaultWidthOf(name)})";

    // 列宽一律是「定宽」：设过就用设置值，没设过就用默认值兜底（时间列 160px，其余 100px）。
    // 以前只写 min-width，表格是 auto 布局，浏览器仍按最长内容把列撑宽（设了 100 却显示 200+），
    // 配合 .bc-table 的 table-layout: fixed，这里写死 width 才会真正生效。
    private int EffectiveWidth(string name) => WidthOf(name) > 0 ? WidthOf(name) : DefaultWidthOf(name);

    private string ColumnWidthStyle(string name) => $"width:{EffectiveWidth(name)}px";

    /// <summary>操作列（编辑/删除等按钮）的固定宽度</summary>
    private const int ActionsColumnWidth = 190;

    /// <summary>批量删除首列（勾选框列）的固定宽度</summary>
    private const int BatchColumnWidth = 40;

    /// <summary>
    /// 这个网格支持批量删除：有删除权限、且删除接口按 <c>ids</c> 集合提交（<see cref="DeleteMode"/> 为 <c>ids</c>）。
    /// 按 <c>id</c>/<c>mstId</c> 单删的接口（如平台管理员 <c>Del(IdRequest)</c>）不支持批量，开关不出现。
    /// </summary>
    private bool SupportsBatchDelete => _canDelete && string.Equals(DeleteMode, "ids", StringComparison.OrdinalIgnoreCase);

    /// <summary>批量删除模式开启且当前网格支持时，表格首列才渲染勾选框</summary>
    private bool BatchSelectVisible => _batchMode && SupportsBatchDelete;

    /// <summary>「设置」下拉里至少有一项可显示时才渲染这个按钮（全都没有就不显示入口）</summary>
    private bool HasSettingsMenuItems => AllowColumnSettings
        || SupportsBatchDelete
        || (!string.IsNullOrWhiteSpace(EffectiveTransferCode) && (_canTemplate || _canExport || _canImport));

    /// <summary>
    /// 表格默认铺满容器：<c>width:100%</c> + <c>table-layout: fixed</c>，
    /// 容器比各列定宽之和大时，多出来的宽度按列宽比例摊给每一列（列变宽、不会在右侧留白）。
    /// <c>min-width</c> 是各列定宽之和：容器窄到放不下时表格不再压缩，改为 .bc-table-wrap 横向滚动，
    /// 保证每列都不小于设置的宽度（默认 100px，时间列 160px）。
    /// </summary>
    private string TableWidthStyle => IsGridBodyEmpty
        // 空表（等待中或真的没数据）：不钉 min-width（各列定宽之和），否则表格比容器宽，
        // 平白多一条横向滚动条，覆盖层还得按表格宽居中 → 在可视区里看着偏右。
        // 同时让表格占满 .bc-table-wrap 的高度，覆盖层再按表头高度往下铺满剩余区域。
        ? "width:100%;height:100%"
        : $"width:100%;min-width:{_fields.Sum(x => EffectiveWidth(x.Name)) + (ShowActionsColumn ? ActionsColumnWidth : 0) + (BatchSelectVisible ? BatchColumnWidth : 0)}px";

    /// <summary>表格里一行数据都没有（等待中、查完为空都算）：此时表格不钉各列定宽，避免空表被撑出横向滚动条。</summary>
    private bool IsGridBodyEmpty => _rows.Count == 0;

    /// <summary>当前是不是「查完了但一行都没有」的展示态（等待中不算，等待中显示的是等待层）。</summary>
    private bool IsEmptyGrid => !ShowBusyOverlay && _rows.Count == 0;

    /// <summary>
    /// 等待层要不要盖着：接口在途时盖着（<see cref="_loading"/> 或还原现场前初值的 <see cref="_busyOverlay"/>）。
    /// 接口返回后与数据行同一个渲染批次一起撤掉——不再有「表格已撑出滚动条、数据还被盖着」的停留帧。
    /// </summary>
    private bool ShowBusyOverlay => _loading || _busyOverlay;

    /// <summary>
    /// 操作列是否跟着数据一起出现：首次查询返回前，col / 表头 th / 查询行 th / 行内 td 全部不渲染，
    /// 只留数据列（数据列的表头来自静态字段定义，首帧就有，所以不存在同样的空窗）。
    /// 每次查询期间的隐藏不在这里做——这里删列会让表头其它列重新分配宽度、查一次抖一次；
    /// 改成查询/等待期间给表格挂 <c>bc-actions-busy</c>，由 CSS 只把数据行（tbody td）的
    /// <c>visibility</c> 设成 hidden：表头「操作」和查询行那一格照常显示，按钮看不见也点不到，
    /// 列宽保留。见 app.css「查询期间只隐藏数据行的操作按钮」。
    /// </summary>
    private bool ShowActionsColumn => AllowActions && _firstQueryDone;

    /// <summary>
    /// 空数据时的一句话引导：有查询条件就提示改条件，否则提示去新增（页面可以用 <see cref="EmptyHint"/> 覆盖）。
    /// </summary>
    private string EmptyHintText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(EmptyHint))
            {
                return EmptyHint;
            }

            var filtering = !string.IsNullOrWhiteSpace(_keyword)
                            || _enumFilters.Values.Any(x => !string.IsNullOrWhiteSpace(x))
                            || _columnFilters.Values.Any(x => !string.IsNullOrWhiteSpace(x))
                            || _columnFilterTo.Values.Any(x => !string.IsNullOrWhiteSpace(x))
                            || !string.IsNullOrWhiteSpace(_createdFrom)
                            || !string.IsNullOrWhiteSpace(_createdTo);

            if (filtering)
            {
                return "没有符合当前查询条件的记录，换个条件或清空查询再试一次。";
            }

            return _canCreate ? "还没有数据，点右上角「新增」录入第一条。" : "还没有数据。";
        }
    }

    /// <summary>
    /// 每列的最小宽度（默认 100px，时间列 160px）。注意不要写 max-width：铺满容器时列要能被摊宽，
    /// 写死 max-width 会把多出来的空间挡掉、右侧反而留白。
    /// </summary>
    private string ColumnMinStyle(string name)
    {
        var width = EffectiveWidth(name);
        return $"width:{width}px;min-width:{width}px";
    }

    // 单元格内容的宽度上限：auto 布局下列宽会跟着“最长的行内容”无限变宽，
    // 所以没手工设过列宽时按 .bc-cell 的 500px 截断（超出省略号），手工设过就跟着列宽走、允许超过 500
    private string CellMaxStyle(string name) => WidthOf(name) > 0 ? $"max-width:{WidthOf(name)}px" : string.Empty;

    /// <summary>打开列设置弹窗（宽度、顺序、显隐都在弹窗里改，不再挤在工具栏下方）；同时懒加载编号规则候选</summary>
    /// <remarks>
    /// 每次都重新拉一次偏好（<c>LoadPrefsAsync(force: true)</c>）：这一页的设置可能在别的标签页 / 别的设备上改过，
    /// 或者管理员刚「一键下发」过新默认，拿上一次打开时缓存在内存里的值会让人以为「别人改的没生效」。
    /// </remarks>
    private async Task OpenColumnPanelAsync()
    {
        _columnPanelOpen = true;
        await LoadPrefsAsync(force: true);
        await EnsureNumberRulesAsync();
        StateHasChanged();
    }

    private void CloseColumnPanel() => _columnPanelOpen = false;

    /// <summary>设置某列的宽度（像素；0=自动）。同时更新 <see cref="_widths"/> 与偏好里的 Width。</summary>
    private async Task SetColumnWidthAsync(string name, object? value)
    {
        var width = int.TryParse(value?.ToString(), out var parsed) ? Math.Clamp(parsed, 40, 800) : 0;
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.Width = width;
        }

        if (width > 0)
        {
            _widths[name] = width;
        }
        else
        {
            _widths.Remove(name);
        }

        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>该列是不是「手动添加」的（页面没声明、用户在列设置里自己加的）</summary>
    private bool IsManualColumn(string name)
        => _columnPrefs.Any(p => p.Added && string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 可手动添加的实体字段：接口字段元数据里有、但页面没声明的那些。
    /// 用元数据而不是“从数据里猜”，所以列名、类型、枚举候选值都和表单保持一致。
    /// </summary>
    private IEnumerable<KeyValuePair<string, UiFieldMeta>> AvailableManualFields()
        => _meta
            .Where(x => !_fieldCatalog.Any(f => string.Equals(f.Name, x.Key, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.Value.Title, StringComparer.OrdinalIgnoreCase);

    /// <summary>把偏好里“手动添加”的列按实体元数据装回字段清单（刷新/换页后列不能丢）</summary>
    private void MaterializeManualColumns()
    {
        foreach (var pref in _columnPrefs.Where(p => p.Added && !string.IsNullOrWhiteSpace(p.Field)))
        {
            if (_fieldCatalog.Any(f => string.Equals(f.Name, pref.Field, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!_meta.TryGetValue(pref.Field, out var meta))
            {
                // 联表字段（JoinFields 里声明的、或用户手输加进列设置的）在实体元数据里没有，
                // 按文本列原样装回；确实连数据里都不存在的字段才跳过，别让页面报错
                var joinField = _joinFieldNames.FirstOrDefault(n => string.Equals(n, pref.Field, StringComparison.OrdinalIgnoreCase));
                if (joinField is null && !pref.Join)
                {
                    continue;
                }

                joinField ??= pref.Field;
                _joinFieldNames.Add(joinField);
                _fieldCatalog.Add(new UiFieldDefinition
                {
                    Name = pref.Field,
                    Title = string.IsNullOrWhiteSpace(pref.Title) ? joinField : pref.Title,
                    Kind = "text"
                });
                continue;
            }

            _fieldCatalog.Add(Enrich(new UiFieldDefinition
            {
                Name = pref.Field,
                Title = string.IsNullOrWhiteSpace(pref.Title) ? PlainLabel(meta.Title) : pref.Title,
                Kind = meta.Kind
            }));
        }
    }

    /// <summary>
    /// 手动添加一列：优先用下拉里挑的实体字段；也可以在输入框里手写「接口返回、但实体元数据里没有」的
    /// 联表字段名（如 UiJoinDemo 的 tenantName/orgName），这样联表字段不必只能写在页面代码里。
    /// </summary>
    private async Task AddManualColumnAsync()
    {
        var typed = (_manualFieldName ?? string.Empty).Trim();
        var name = !string.IsNullOrWhiteSpace(_manualFieldPick) ? _manualFieldPick! : typed;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        string title;
        string kind;
        var isJoinField = false;
        if (_meta.TryGetValue(name, out var meta))
        {
            title = PlainLabel(meta.Title);
            kind = meta.Kind;
        }
        else if (RowHasField(name))
        {
            // 联表字段：元数据里没有，类型按文本展示（数值/布尔原样输出也不会难看）
            isJoinField = true;
            _joinFieldNames.Add(name);
            title = name;
            kind = "text";
        }
        else
        {
            Toast.Danger($"接口没有返回字段「{name}」，先确认它出现在列表数据里（联表字段要接口 SELECT 出来）。");
            StateHasChanged();
            return;
        }

        if (!_fieldCatalog.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _fieldCatalog.Add(isJoinField
                ? new UiFieldDefinition { Name = name, Title = title, Kind = kind }
                : Enrich(new UiFieldDefinition { Name = name, Title = title, Kind = kind }));
        }

        ApplyColumnPrefs();
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.Added = true;
            pref.Visible = true;
            // 加列时顺手填的「查询字段」（如 t.Name）一起存进去，省得加完再翻回来补一次
            if (!string.IsNullOrWhiteSpace(_manualQueryField))
            {
                pref.QueryField = _manualQueryField!.Trim();
            }
        }

        _manualQueryField = null;

        _widths.Remove(name);
        ApplyColumnPrefs();
        _manualFieldPick = null;
        _manualFieldName = null;
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>当前页数据里是否存在这个字段（用于手输联表字段名时的存在性校验）</summary>
    private bool RowHasField(string name)
        => _rows.Any(row => row.TryGetValue(name, out var value)
            && value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined);

    /// <summary>移除一个手动添加的列（页面自带的列不允许删，只能隐藏）</summary>
    private async Task RemoveManualColumnAsync(string name)
    {
        if (!IsManualColumn(name))
        {
            return;
        }

        _fieldCatalog.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        _columnPrefs.RemoveAll(p => p.Added && string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        _widths.Remove(name);
        _columnFilters.Remove(name);
        _columnFilterTo.Remove(name);
        ApplyColumnPrefs();
        await SavePrefsAsync();
        await LoadAsync();
        StateHasChanged();
    }

    private async Task SetColumnVisibleAsync(string name, bool visible)
    {
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.Visible = visible;
        }

        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>设置某列的显示名称（留空 = 用页面声明的默认标题）</summary>
    private async Task SetColumnTitleAsync(string name, object? value)
    {
        var title = value?.ToString()?.Trim();
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.Title = string.IsNullOrWhiteSpace(title) ? null : title;
        }

        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    private async Task MoveColumnAsync(string name, int delta)
    {
        SyncColumnPrefs();
        var index = _columnPrefs.FindIndex(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _columnPrefs.Count)
        {
            return;
        }

        (_columnPrefs[index], _columnPrefs[target]) = (_columnPrefs[target], _columnPrefs[index]);
        for (var i = 0; i < _columnPrefs.Count; i++)
        {
            _columnPrefs[i].Order = i;
        }

        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 恢复默认：删掉自己的列偏好，重新套用页面默认（管理员点「设为默认」存下的那套）；没有默认就回到页面声明的列。
    /// 这里故意不再回写偏好：否则「恢复默认」会立刻把默认冻结成用户自己的偏好，管理员之后改默认他就不跟着变了。
    /// </summary>
    private async Task ResetColumnsAsync()
    {
        var result = await Api.PostAsync<UiGridPrefData>("/api/UiGrid/ResetPref", new Dictionary<string, object?> { ["pageKey"] = PrefKey });
        if (result.Succeeded && result.Data is not null)
        {
            _hasGridDefault = result.Data.HasDefault;
            ApplyPrefs(result.Data);
            Toast.Success(result.Data.Found ? "已恢复为管理员设置的默认列" : "已恢复默认列");
        }
        else
        {
            ApplyPrefs(new UiGridPrefData());
            Toast.Danger(result.Message ?? "恢复默认失败");
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>设为默认（管理员）：把当前列设置、默认排序、查询行开关一起存成该页面的默认</summary>
    private async Task SaveGridDefaultAsync()
    {
        SyncColumnPrefs();
        var payload = new Dictionary<string, object?>
        {
            ["pageKey"] = PrefKey,
            ["columnsJson"] = JsonSerializer.Serialize(_columnPrefs, PrefJson),
            ["sortField"] = _sortField,
            ["sortDesc"] = _sortDesc,
            ["showFilterRow"] = _filterRowVisible
        };

        var result = await Api.PostAsync<bool>("/api/UiGrid/SaveDefault", payload);
        if (result.Succeeded && result.Data)
        {
            _hasGridDefault = true;
            _usingGridDefault = false;
            Toast.Success("已设为默认：其他用户没设过列设置时（以及点「恢复默认」时）都会用这套。");
        }
        else
        {
            Toast.Danger(result.Message ?? "设为默认失败");
        }
    }

    /// <summary>
    /// 一键下发（管理员）：把当前列设置（含每列的「查询字段」、排序、查询行开关）覆盖成该页面的默认，
    /// 并把本租户所有已有的用户列设置一起改写——不是「只给没设过的人用」，而是主动覆盖所有人。
    /// </summary>
    private async Task PushAllColumnsAsync()
    {
        SyncColumnPrefs();
        var accepted = await Confirm.AskAsync(new UiConfirmRequest
        {
            Title = "一键下发",
            Message = "会把当前列设置（列顺序、显隐、列宽、列名、查询字段、查询行开关、默认排序）覆盖到本租户所有用户的这一页，包括他们自己改过的设置。确认继续？",
            ConfirmText = "覆盖所有用户"
        });
        if (!accepted)
        {
            return;
        }

        var payload = new Dictionary<string, object?>
        {
            ["pageKey"] = PrefKey,
            ["columnsJson"] = JsonSerializer.Serialize(_columnPrefs, PrefJson),
            ["sortField"] = _sortField,
            ["sortDesc"] = _sortDesc,
            ["showFilterRow"] = _filterRowVisible
        };

        var result = await Api.PostAsync<int>("/api/UiGrid/PushAll", payload);
        if (result.Succeeded)
        {
            _hasGridDefault = true;
            Toast.Success($"已下发：覆盖 {result.Data} 个用户的列设置，其余用户按这套默认打开。");
        }
        else
        {
            Toast.Danger(result.Message ?? "一键下发失败");
        }
    }

    /// <summary>恢复出厂（管理员）：清掉该页面的管理员默认和本租户所有用户的列设置，全部回到页面声明的列</summary>
    private async Task ResetAllColumnsAsync()
    {
        var accepted = await Confirm.AskAsync(new UiConfirmRequest
        {
            Title = "恢复出厂",
            Message = "会清掉这一页的默认列设置，以及本租户所有用户的列设置（列顺序、显隐、列宽、列名、时间格式、查询行开关）。字段本身不会被删除，确认继续？",
            ConfirmText = "恢复出厂"
        });
        if (!accepted)
        {
            return;
        }

        var result = await Api.PostAsync<bool>("/api/UiGrid/ResetAll", new Dictionary<string, object?> { ["pageKey"] = PrefKey });
        if (!result.Succeeded || !result.Data)
        {
            Toast.Danger(result.Message ?? "恢复出厂失败");
            return;
        }

        _hasGridDefault = false;
        _usingGridDefault = false;
        // 全部回到页面声明的列：宽度自动（清掉 _widths）、排序清空、查询行按默认显示
        ApplyPrefs(new UiGridPrefData());
        _pageIndex = 1;
        Toast.Success("已恢复出厂列设置。");
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 列头排序：三态循环（未排序 → 顺序 → 倒序 → 回到默认/未排序）
    /// </summary>
    private async Task ToggleSortAsync(string name)
    {
        var isCurrent = string.Equals(_sortField, name, StringComparison.OrdinalIgnoreCase);
        if (!isCurrent)
        {
            // 第一次点：顺序
            _sortField = name;
            _sortDesc = false;
        }
        else if (!_sortDesc)
        {
            // 第二次点：倒序
            _sortDesc = true;
        }
        else
        {
            // 第三次点：恢复默认（服务端默认排序，不带排序参数）
            _sortField = null;
            _sortDesc = false;
        }

        _pageIndex = 1;
        await LoadAsync();
        await SavePrefsAsync();
    }

    private string SortClass(string name)
        => string.Equals(_sortField, name, StringComparison.OrdinalIgnoreCase) ? "bc-th-sorted" : string.Empty;

    private string SortMark(string name)
        => string.Equals(_sortField, name, StringComparison.OrdinalIgnoreCase) ? (_sortDesc ? "↓" : "↑") : "⇅";

    /// <summary>列头排序按钮的悬停提示，说明当前处于三态中的哪一档</summary>
    private string SortTitle(string name)
    {
        if (!string.Equals(_sortField, name, StringComparison.OrdinalIgnoreCase))
        {
            return "点击按此列顺序排序（再点一次倒序，第三次恢复默认）";
        }

        return _sortDesc ? "当前倒序，再点一次恢复默认排序" : "当前顺序，再点一次倒序";
    }

    /// <summary>把表格元素交给前端脚本挂列宽拖拽手柄（拖动结束回调 OnColumnsResized）</summary>
    private async Task InitResizableAsync()
    {
        if (!AllowColumnSettings)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("bcGrid.init", _tableRef, _selfRef);
        }
        catch (JSException)
        {
            // 静态预渲染阶段没有 JS 运行时，忽略
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// 垃圾站弹窗里的表格也允许手动拖列宽：它不参与「列设置」偏好，宽度由 grid.js 的
    /// <c>bcGrid.initResizable</c> 直接存 localStorage（按控制器区分，下次打开还是这份宽度）。
    /// 每次渲染都调一次是安全的：脚本内部只在第一次换算列宽，之后只补缺失的拖拽手柄。
    /// </summary>
    private async Task InitRecycleResizableAsync()
    {
        if (!_recycleOpen || _recycleRows.Count == 0)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("bcGrid.initResizable", _recycleTableRef, $"bc:col-widths:recycle:{Controller}");
        }
        catch (JSException)
        {
            // 静态预渲染阶段没有 JS 运行时，忽略
        }
        catch (InvalidOperationException)
        {
            // 弹窗已关闭（表格元素被移除）
        }
    }

    /// <summary>
    /// 列表重新查询之前把网格滚回顶部。
    /// <c>.bc-table-wrap</c> 是 <c>overflow:auto</c> 的滚动容器，它的 <c>scrollTop</c> 不在 Blazor 的渲染树里、
    /// 换数据也不会自己归零：用户滚到中间或底部再点「查询」/ 换每页条数 / 翻页时，新结果的第一行落在视口上方，
    /// 看到的只是「行内容换了、位置没动」，观感像没刷新（翻页也接不上第一页）。
    /// 只重置纵向（横向滚到「操作」列是有意的），实际归零在 grid.js 的 <c>bcGrid.resetScroll</c>。
    /// </summary>
    private async Task ResetGridScrollAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("bcGrid.resetScroll", _tableRef);
        }
        catch (JSException)
        {
            // 静态预渲染阶段没有 JS 运行时，忽略
        }
        catch (InvalidOperationException)
        {
            // 组件已销毁（切页）
        }
    }

    /// <summary>
    /// 把「正在查询 / 暂无数据」覆盖层钉在当前可视区里。
    /// 网格容器 <c>.bc-table-wrap</c> 是 <c>overflow:auto</c> 的滚动容器，同时又是
    /// <c>position:relative</c> 的包含块 —— 绝对定位的覆盖层属于滚动内容，会跟着一起卷走。
    /// 所以只要数据多到出现纵向滚动条、用户滚到下面再点刷新，加载框就画在视口上方（看不到）。
    /// 位置计算全在 grid.js 的 <c>pinOverlays</c>，这里每次渲染后触发一次即可
    /// （覆盖层是这一帧才挂上的，光靠 scroll / resize 事件不会重算）。
    /// </summary>
    private async Task PinGridOverlayAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("bcGrid.pinOverlay", _tableRef);
        }
        catch (JSException)
        {
            // 静态预渲染阶段没有 JS 运行时，忽略
        }
        catch (InvalidOperationException)
        {
            // 组件已销毁（切页）
        }
    }

    /// <summary>列宽拖动结束：记住宽度并持久化</summary>
    [JSInvokable]
    public async Task OnColumnsResized(string widthsJson)
    {
        if (string.IsNullOrWhiteSpace(widthsJson))
        {
            return;
        }

        Dictionary<string, int>? widths = null;
        try
        {
            widths = JsonSerializer.Deserialize<Dictionary<string, int>>(widthsJson, PrefJson);
        }
        catch (JsonException)
        {
            return;
        }

        if (widths is null)
        {
            return;
        }

        foreach (var pair in widths)
        {
            if (pair.Value > 0)
            {
                _widths[pair.Key] = pair.Value;
            }
        }

        SyncColumnPrefs();
        await SavePrefsAsync();
    }

    private string? LabelOf(string name) => _labels.TryGetValue(name, out var spec) ? spec : null;

    private bool IsHidden(string name)
        => Hidden.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)) || UiFieldCatalog.IsInternal(name);

    /// <summary>该规格是否由页面在表单字段里显式声明（显式声明的内部列也要渲染）</summary>
    private static bool IsDeclaredIn(string spec, string[]? declared)
    {
        if (declared is null || declared.Length == 0)
        {
            return false;
        }

        var name = spec.Split('|')[0].Trim();
        return declared.Any(x => string.Equals(x.Split('|')[0].Trim(), name, StringComparison.OrdinalIgnoreCase));
    }

    private string Cell(Dictionary<string, JsonElement> row, UiFieldDefinition field)
    {
        // 页面先接管这一列的文本；不接管（返回 null）才走默认格式化
        if (CellFormatter is not null)
        {
            var custom = CellFormatter(row, field);
            if (custom is not null)
            {
                return custom;
            }
        }

        if (!TryGet(row, field.Name, out var value))
        {
            return "—";
        }

        var merged = new UiFieldDefinition
        {
            Name = field.Name,
            Title = field.Title,
            Kind = field.Kind,
            Required = field.Required,
            Options = field.Options.Count > 0
                ? field.Options
                : UiFieldCatalog.ParseOptions(LabelOf(field.Name))
        };

        // 带 dict: 的列：格子显示字典文案（网页端 / 主表 …），而不是库里的数字。
        // 查询行和表单本来就按字典渲染，列表单元格不映射的话，同一样东西会出现「数字 + 中文」两种写法。
        if (merged.Kind == "select"
            && !string.IsNullOrWhiteSpace(field.DictType)
            && _dictOptions.TryGetValue(field.DictType!.Trim(), out var dictOptions))
        {
            var raw = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
            foreach (var option in dictOptions)
            {
                if (string.Equals(option.Key, raw?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return option.Value;
                }
            }
        }

        // 日期 / 日期时间列按列设置里配的格式渲染（用户可在「列设置」里改成 yyyy/MM/dd HH:mm 之类）；
        // 没配时 Format 会按值本身回落（日期列 yyyy-MM-dd、日期时间列 yyyy-MM-dd HH:mm:ss）
        return UiFieldCatalog.Format(merged, value, IsDateColumn(merged) ? DateFormatOf(merged.Name) : null);
    }
}
