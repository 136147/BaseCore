// EntityCrud（partial）：查询条件：快捷查询条 / 查询设置、表头查询行、枚举筛选、字典候选、固定过滤编码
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
    /// <summary>列设置「编号规则」下拉的候选：编码 → 名称（首次打开列设置时从 SysNumberRule/List 拉取）</summary>
    private readonly List<KeyValuePair<string, string>> _numberRules = [];

    /// <summary>编号规则候选是否已拉取过（失败时复位，下次打开列设置再试）</summary>
    private bool _numberRulesLoaded;

    /// <summary>
    /// 模糊查询框绑定的列：页面声明的 <see cref="SearchField"/>；
    /// 没声明就退回第一个可见文本列——需求要求“所有网格都默认带一个模糊查询框”，
    /// 不能因为页面忘了写 SearchField 就整页没有模糊查询。
    /// </summary>
    private string? FuzzyFieldName
        => !string.IsNullOrWhiteSpace(SearchField)
            ? SearchField
            : _fields.FirstOrDefault(f => string.Equals(f.Kind, "text", StringComparison.OrdinalIgnoreCase)
                                         || string.Equals(f.Kind, "textarea", StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>模糊查询框对应的列名（弹窗里展示用）</summary>
    private string FuzzyFieldTitle
    {
        get
        {
            var name = FuzzyFieldName;
            if (string.IsNullOrWhiteSpace(name))
            {
                return "关键字";
            }

            // 注意：C# 14 里 field 是属性访问器中的关键字，这里的局部变量不能叫 field
            var target = _allFields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            return target is null ? name! : TitleOf(target);
        }
    }

    /// <summary>
    /// 能配成快捷查询控件的列：当前可见（列设置里勾着）+ 没被页面固定过滤 + 类型可查。
    /// 密码/图标/多选这类列没有“查”的语义，不给配，免得生成一个查不出东西的控件。
    /// </summary>
    private IEnumerable<UiFieldDefinition> QuickConfigFields()
        => _fields.Where(field => !string.IsNullOrWhiteSpace(field.Name)
                                  && IsQuickQueryable(field)
                                  && (FixedFilters is null || !FixedFilters.ContainsKey(field.Name)));

    private static bool IsQuickQueryable(UiFieldDefinition field)
    {
        var kind = field.Kind.ToLowerInvariant();
        return kind is not ("password" or "icon" or "multiselect");
    }

    /// <summary>当前要在网格上方渲染成快捷控件的列（按可见列顺序）</summary>
    private IEnumerable<UiFieldDefinition> QuickQueryFields()
        => QuickConfigFields().Where(field => _quickFields.Contains(field.Name));

    /// <summary>加载「查询设置」偏好（SYS_USER_QUERY_PREF），坏了就当没配过</summary>
    private async Task LoadQueryPrefsAsync()
    {
        var result = await Api.PostAsync<UiQueryPrefData>("/api/UiQueryPref/Pref",
            new Dictionary<string, object?> { ["pageKey"] = PrefKey });
        if (!result.Succeeded || result.Data is not { Found: true } data || string.IsNullOrWhiteSpace(data.QueryJson))
        {
            return;
        }

        try
        {
            // 必须用 PrefJson（camelCase + 大小写不敏感读取）：保存时写的是 {"fields":[...]}，
            // 早期那版独立查询条组件存的是 PascalCase 的 {"Fields":[...]}，两边都要能读出来。
            var pref = JsonSerializer.Deserialize<QueryPrefJson>(data.QueryJson!, PrefJson);
            if (pref?.Fields is null)
            {
                return;
            }

            _quickFields.Clear();
            foreach (var field in pref.Fields)
            {
                if (!string.IsNullOrWhiteSpace(field))
                {
                    _quickFields.Add(field);
                }
            }
        }
        catch (JsonException)
        {
            // 配置坏了就当没设过，用默认值（只有模糊查询框）
        }
    }

    /// <summary>保存「查询设置」偏好</summary>
    private async Task SaveQueryPrefsAsync()
    {
        var json = JsonSerializer.Serialize(new QueryPrefJson { Fields = [.. _quickFields], Visible = true }, PrefJson);
        try
        {
            var result = await Api.PostAsync<bool>("/api/UiQueryPref/SavePref", new Dictionary<string, object?>
            {
                ["pageKey"] = PrefKey,
                ["queryJson"] = json
            });

            if (!result.Succeeded || !result.Data)
            {
                Toast.Danger(result.Message ?? "查询设置保存失败。");
            }
        }
        catch (Exception ex)
        {
            Toast.Danger("查询设置保存失败：" + ex.Message);
        }
    }

    /// <summary>勾选/取消某个快捷查询控件。取消时把这一列已经填的条件一起清掉，不然会“看不见却还在过滤”</summary>
    private async Task SetQuickFieldAsync(string name, bool enabled)
    {
        bool changed = false;
        if (enabled)
        {
            _quickFields.Add(name);
        }
        else
        {
            _quickFields.Remove(name);
            changed = _columnFilters.Remove(name);
            changed |= _columnFilterTo.Remove(name);
            changed |= _enumFilters.Remove(name);
        }

        if (changed)
        {
            _pageIndex = 1;
            await LoadAsync();
        }

        await SaveQueryPrefsAsync();
        StateHasChanged();
    }

    /// <summary>恢复默认：清掉所有快捷查询控件，只留模糊查询框</summary>
    private async Task ResetQuickFieldsAsync()
    {
        if (_quickFields.Count == 0)
        {
            return;
        }

        var removed = _quickFields.ToList();
        _quickFields.Clear();
        var changed = false;
        foreach (var name in removed)
        {
            changed |= _columnFilters.Remove(name);
            changed |= _columnFilterTo.Remove(name);
            changed |= _enumFilters.Remove(name);
        }

        if (changed)
        {
            _pageIndex = 1;
            await LoadAsync();
        }

        await SaveQueryPrefsAsync();
        StateHasChanged();
    }

    /// <summary>查询设置偏好 JSON 的形状（与 QuerySettingBar 一致，存 SYS_USER_QUERY_PREF.QueryJson）</summary>
    private sealed class QueryPrefJson
    {
        public string[]? Fields { get; set; }

        public bool? Visible { get; set; }
    }

    /// <summary>可以下拉筛选的字段：带枚举/固定候选值的列（状态、类型这类），内部列与来源型多选除外</summary>
    private IEnumerable<UiFieldDefinition> FilterFields()
        => _fields.Where(field => field.Options.Count > 0
                                  && !string.IsNullOrWhiteSpace(field.Name)
                                  && field.Source is null
                                  && (FixedFilters is null || !FixedFilters.ContainsKey(field.Name)));

    private string? FilterValueOf(string name) => _enumFilters.TryGetValue(name, out var value) ? value : null;

    /// <summary>枚举筛选变化：空值=取消该筛选，然后从第一页重查</summary>
    private async Task OnEnumFilterChangedAsync(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _enumFilters.Remove(name);
        }
        else
        {
            _enumFilters[name] = value;
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    private async Task ClearEnumFiltersAsync()
    {
        if (_enumFilters.Count == 0)
        {
            return;
        }

        _enumFilters.Clear();
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    private bool IsColumnVisible(string name)
        => _fields.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>当前是否有任何查询条件（关键字 / 枚举筛选 / 查询行 / 创建时间），用于决定要不要显示「重置」</summary>
    private bool HasActiveFilters()
        => !string.IsNullOrWhiteSpace(_keyword)
           || _enumFilters.Count > 0
           || _columnFilters.Count > 0
           || _columnFilterTo.Count > 0
           || !string.IsNullOrWhiteSpace(_createdFrom)
           || !string.IsNullOrWhiteSpace(_createdTo);

    /// <summary>一键重置查询：关键字、枚举筛选、查询行、创建时间全部清掉后重查</summary>
    private async Task ResetFiltersAsync()
    {
        _keyword = string.Empty;
        _enumFilters.Clear();
        _columnFilters.Clear();
        _columnFilterTo.Clear();
        // 创建时间必须置 null（不是空串）：AppendQueryRowFilters 用 is null 判断“没设置”，
        // 空串会被当成日期值拼进去，后端解析失败直接返回空列表。
        _createdFrom = null;
        _createdTo = null;
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>字段类型的中文标签（列设置里只读展示，也用做查询行的占位提示）</summary>
    private string TypeLabelOf(UiFieldDefinition field) => field.Kind.ToLowerInvariant() switch
    {
        "number" => "数字",
        "bool" or "switch" => "布尔",
        "date" => "日期",
        "datetime" => "日期时间",
        "password" => "密码",
        "textarea" => "长文本",
        "select" => "下拉",
        "custom" => "自定义",
        _ => "文本"
    };

    /// <summary>
    /// 这一列是不是「派生列」（kind=custom，数据来自接口里的非实体字段）：
    /// 只显示 <c>CellTemplates</c> 的内容，不能当查询条件、也不能排序——动态条件只认实体上真实存在的列，
    /// 发了派生字段服务端会 400「不支持的查询字段」。
    /// </summary>
    private bool IsCustomColumn(string name)
        => string.Equals(FieldOf(name)?.Kind, "custom", StringComparison.OrdinalIgnoreCase);

    /// <summary>查询格用哪种控件：下拉 / 日期 / 数字输入 / 文本输入</summary>
    private string FilterModeOf(UiFieldDefinition field)
    {
        if (string.Equals(field.Kind, "number", StringComparison.OrdinalIgnoreCase))
        {
            return "number";
        }

        if (string.Equals(field.Kind, "date", StringComparison.OrdinalIgnoreCase))
        {
            return "date";
        }

        if (string.Equals(field.Kind, "select", StringComparison.OrdinalIgnoreCase)
            || string.Equals(field.Kind, "bool", StringComparison.OrdinalIgnoreCase)
            || string.Equals(field.Kind, "switch", StringComparison.OrdinalIgnoreCase))
        {
            return "select";
        }

        // 日期时间列按“当天”筛，用日期控件更顺手
        return string.Equals(field.Kind, "datetime", StringComparison.OrdinalIgnoreCase) ? "date" : "text";
    }

    /// <summary>
    /// 查询下拉的候选项：优先数据字典（规格里写了 <c>dict:字典编码</c>，像状态列那样与字典项一致），
    /// 其次页面声明的候选值，最后布尔列给“是/否”。
    /// </summary>
    private List<KeyValuePair<string, string>> FilterOptionsOf(UiFieldDefinition field)
    {
        if (FilterOptionSources is not null
            && !string.IsNullOrWhiteSpace(field.Name)
            && FilterOptionSources.TryGetValue(field.Name, out var supplied)
            && supplied is { Count: > 0 })
        {
            return supplied.ToList();
        }

        if (!string.IsNullOrWhiteSpace(field.DictType)
            && _dictOptions.TryGetValue(field.DictType!.Trim(), out var dictionary))
        {
            return dictionary;
        }

        if (field.Options.Count > 0)
        {
            return field.Options.ToList();
        }

        return string.Equals(field.Kind, "bool", StringComparison.OrdinalIgnoreCase)
               || string.Equals(field.Kind, "switch", StringComparison.OrdinalIgnoreCase)
            ? new List<KeyValuePair<string, string>>
            {
                new("true", "是"),
                new("false", "否")
            }
            : new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// 派生列是否被页面显式声明为「可查询」（见 <see cref="FilterableCustomColumns"/>）：
    /// 声明了的列，查询行照常出输入框，服务端负责把名字翻成子查询。
    /// </summary>
    private bool IsFilterableCustomColumn(string name)
        => FilterableCustomColumns is not null
           && FilterableCustomColumns.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>这一列是否在查询行里出查询框（列设置里的「查询」开关，默认开）</summary>
    private bool IsColumnFilterEnabled(string name)
        => (!IsCustomColumn(name) || IsFilterableCustomColumn(name))
           && (_columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase))?.Filter ?? true);

    /// <summary>切换某一列的查询框开关（只影响查询行，不影响列显隐）</summary>
    private async Task SetColumnFilterEnabledAsync(string name, bool enabled)
    {
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.Filter = enabled;
        }

        if (!enabled)
        {
            _columnFilters.Remove(name);
            _columnFilterTo.Remove(name);
        }

        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>这一列是不是时间列（date/datetime），只有它们能配“按日期/按日期范围”和显示格式</summary>
    private static bool IsDateColumn(UiFieldDefinition field)
        => string.Equals(field.Kind, "date", StringComparison.OrdinalIgnoreCase)
           || string.Equals(field.Kind, "datetime", StringComparison.OrdinalIgnoreCase);

    /// <summary>这一列是不是文本列：编号规则只允许绑到文本列（数字/日期/开关列塞流水号没有意义）</summary>
    private static bool IsTextColumn(UiFieldDefinition? field)
        => string.Equals(field?.Kind, "text", StringComparison.OrdinalIgnoreCase);

    /// <summary>按字段名找定义（列设置里的只读/可编辑判定用）</summary>
    private UiFieldDefinition? FieldOf(string name)
        => _allFields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
           ?? _fieldCatalog.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>用户给这一列设的日期/时间格式（空 = 用系统默认：date 为 yyyy-MM-dd，datetime 为 yyyy-MM-dd HH:mm:ss）</summary>
    private string? DateFormatOf(string name)
        => _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase))?.DateFormat?.Trim();

    /// <summary>设置某列的日期/时间显示格式（留空恢复默认）；格式串非法时提示并且不保存</summary>
    private async Task SetColumnDateFormatAsync(string name, object? value)
    {
        // 时间格式是列的统一展示口径，只有管理员能改（非管理员在列设置里只看到只读的生效格式）
        if (!_isGridAdmin)
        {
            Toast.Danger("只有管理员可以修改列的时间格式。");
            StateHasChanged();
            return;
        }

        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is null)
        {
            return;
        }

        var format = value?.ToString()?.Trim();
        if (!string.IsNullOrWhiteSpace(format) && !IsValidDateFormat(format))
        {
            Toast.Danger($"「{format}」不是合法的日期格式，常见写法点右侧 ! 查看。");
            StateHasChanged();
            return;
        }

        pref.DateFormat = string.IsNullOrWhiteSpace(format) ? null : format;
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>格式示例统一用一个固定时刻，示例文案才不会每次刷新都在跳</summary>
    private static readonly DateTime FormatProbeTime = new(2026, 11, 6, 21, 17, 35);

    /// <summary>
    /// 判断是不是合法的 .NET 自定义日期时间格式。
    /// 注意：<c>DateTime.ToString("qqq")</c> <b>不会</b>抛异常——不认识的字符会被原样输出，
    /// 所以只看 try/catch 会把「qqq/@@@」这种垃圾串放过去，必须再要求至少出现一个时间占位符。
    /// </summary>
    private static bool IsValidDateFormat(string format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return false;
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(format, @"(y+|M+|d+|H+|h+|m+|s+|f+|t+)"))
        {
            return false;
        }

        try
        {
            var sample = FormatProbeTime.ToString(format);
            return !string.IsNullOrWhiteSpace(sample) && sample.Any(char.IsDigit);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>用固定示例时刻试格式化：既做合法性校验，也给示例文案用</summary>
    private static bool TryFormatDateNow(string format, out string sample)
    {
        try
        {
            sample = FormatProbeTime.ToString(format);
            return !string.IsNullOrWhiteSpace(sample) && sample.Any(char.IsDigit);
        }
        catch (FormatException)
        {
            sample = string.Empty;
            return false;
        }
    }

    /// <summary>日期/时间格式的说明与示例（挂在输入框与 ! 按钮的 title 上）</summary>
    private string DateFormatHelpText(string name)
    {
        var effective = EffectiveDateFormatOf(name);
        var sample = TryFormatDateNow(effective, out var text) ? text : "格式不合法";
        _ = EffectiveDateFormatOf(name, out var isDateOnly);
        var fallback = isDateOnly ? UiFieldCatalog.DefaultDateFormat : UiFieldCatalog.DefaultDateTimeFormat;
        return $"日期显示格式：{effective}\n当前效果：{sample}\n例：yyyy-MM-dd → 2026-11-06；yyyy/MM/dd → 2026/11/06；yyyy-MM-dd HH:mm:ss → 2026-11-06 21:17:35；MM-dd HH:mm → 11-06 21:17\n留空 = 默认 {fallback}";
    }

    /// <summary>当前生效的日期/时间格式（用户没设过就用该列类型的默认值）</summary>
    private string EffectiveDateFormatOf(string name)
        => EffectiveDateFormatOf(name, out _);

    /// <summary>当前生效的格式；<paramref name="isDateOnly"/> 表明这一列是纯日期列（默认 yyyy-MM-dd）</summary>
    private string EffectiveDateFormatOf(string name, out bool isDateOnly)
    {
        var field = _allFields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? _fieldCatalog.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        isDateOnly = string.Equals(field?.Kind, "date", StringComparison.OrdinalIgnoreCase);

        var current = DateFormatOf(name);
        if (!string.IsNullOrWhiteSpace(current))
        {
            return current!;
        }

        return isDateOnly ? UiFieldCatalog.DefaultDateFormat : UiFieldCatalog.DefaultDateTimeFormat;
    }

    /// <summary>格式示例（整块列设置只放一个 !，这里同时给 title 和点开的提示用）</summary>
    private const string DateFormatExamplesTitle =
        "日期格式示例：yyyy-MM-dd → 2026-11-06；yyyy/MM/dd → 2026/11/06；yyyy-MM-dd HH:mm:ss → 2026-11-06 21:17:35；MM-dd HH:mm → 11-06 21:17。留空 = 默认（日期列 yyyy-MM-dd，日期时间列 yyyy-MM-dd HH:mm:ss）";

    /// <summary>点表头的「!」：列出常用写法与它们在同一时刻的效果（不再每行一个按钮）</summary>
    private void ShowDateFormatExamples()
    {
        Toast.Success("日期格式写法（同一时刻 2026-11-06 21:17:35）：" +
                      "yyyy-MM-dd → 2026-11-06；" +
                      "yyyy/MM/dd → 2026/11/06；" +
                      "yyyy-MM-dd HH:mm:ss → 2026-11-06 21:17:35；" +
                      "MM-dd HH:mm → 11-06 21:17；" +
                      $"留空 = 默认（日期列 {UiFieldCatalog.DefaultDateFormat}，日期时间列 {UiFieldCatalog.DefaultDateTimeFormat}）。");
    }

    /// <summary>日期格式输入框的占位提示：按列类型给出各自的默认格式</summary>
    private static string DateFormatPlaceholderOf(UiFieldDefinition field)
        => string.Equals(field.Kind, "date", StringComparison.OrdinalIgnoreCase)
            ? UiFieldCatalog.DefaultDateFormat
            : UiFieldCatalog.DefaultDateTimeFormat;

    /// <summary>这一列绑定的流水号规则编码（空 = 不自动取号）</summary>
    private string? NumberRuleOf(string name)
        => _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase))?.NumberRule?.Trim();

    /// <summary>「编号规则」下拉的选项；已绑定但不在前 200 条里的规则也补一项，避免下拉显示成“未绑定”</summary>
    private IEnumerable<KeyValuePair<string, string>> NumberRuleChoicesOf(string name)
    {
        var current = NumberRuleOf(name);
        foreach (var item in _numberRules)
        {
            yield return item;
        }

        if (!string.IsNullOrWhiteSpace(current)
            && !_numberRules.Any(x => string.Equals(x.Key, current, StringComparison.OrdinalIgnoreCase)))
        {
            yield return new KeyValuePair<string, string>(current!, current + "（未在列表中）");
        }
    }

    /// <summary>设置某列绑定的流水号规则（留空 = 解绑）；下拉选的是规则编码</summary>
    private async Task SetColumnNumberRuleAsync(string name, string? code)
    {
        // 编号规则决定新增时自动取号，属于管理员配置；非文本列塞流水号没有意义
        if (!_isGridAdmin)
        {
            Toast.Danger("只有管理员可以配置列的编号规则。");
            StateHasChanged();
            return;
        }

        if (!IsTextColumn(FieldOf(name)))
        {
            Toast.Danger("只有文本类型的列可以绑定编号规则。");
            StateHasChanged();
            return;
        }

        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is null)
        {
            return;
        }

        pref.NumberRule = string.IsNullOrWhiteSpace(code) ? null : code!.Trim().ToUpperInvariant();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>列设置里「编号规则」下拉的候选（首次打开列设置时拉一次）</summary>
    private async Task EnsureNumberRulesAsync()
    {
        if (_numberRulesLoaded)
        {
            return;
        }

        _numberRulesLoaded = true;
        try
        {
            var body = new Dictionary<string, object?>
            {
                ["pageIndex"] = 1,
                ["pageSize"] = 200,
                ["queryParams"] = new Dictionary<string, object?> { ["filedParams"] = Array.Empty<object>() }
            };
            var result = await Api.PostAsync<UiPagedResult<Dictionary<string, JsonElement>>>("/api/SysNumberRule/List", body);
            if (!result.Succeeded || result.Data?.Datas is null)
            {
                _numberRulesLoaded = false;
                return;
            }

            _numberRules.Clear();
            foreach (var item in result.Data.Datas)
            {
                if (!TryGet(item, "code", out var codeValue))
                {
                    continue;
                }

                var code = UiFieldCatalog.RawOf(codeValue);
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                var title = TryGet(item, "name", out var nameValue) ? UiFieldCatalog.RawOf(nameValue) : null;
                _numberRules.Add(new KeyValuePair<string, string>(code!, string.IsNullOrWhiteSpace(title) ? code! : title!));
            }
        }
        catch (Exception)
        {
            // 规则列表拉不到就只显示“不绑定”，不影响列设置本身
            _numberRulesLoaded = false;
        }
    }

    /// <summary>
    /// 时间列的查询方式：<c>range</c>=按日期范围（默认）、<c>date</c>=按单个日期。
    /// 默认改成范围是用户口径：时间/日期列基本都要按区间看，单日期反而要人再点一次列设置。
    /// 老用户存过 <c>date</c> 的列仍然是单日期（偏好优先），没存过的全部按范围。
    /// </summary>
    private string DateModeOf(string name)
    {
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        return string.Equals(pref?.DateMode?.Trim(), "date", StringComparison.OrdinalIgnoreCase) ? "date" : "range";
    }

    /// <summary>切换时间列的查询方式（单个日期 / 日期范围），写入偏好并清掉这一列已填的条件</summary>
    private async Task SetColumnDateModeAsync(string name, string? mode)
    {
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.DateMode = string.Equals(mode?.Trim(), "date", StringComparison.OrdinalIgnoreCase) ? "date" : "range";
        }

        _columnFilters.Remove(name);
        _columnFilterTo.Remove(name);
        ApplyColumnPrefs();
        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 时间列在列设置里配的「快捷范围」默认值（编码见 <see cref="UiDateRange"/>，空/未知 = 无）。
    /// </summary>
    private string QuickRangeOf(string name)
    {
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        return UiDateRange.Normalize(pref?.QuickRange);
    }

    /// <summary>当前生效的范围类型：快捷查询条上选过的优先，否则取列设置里的默认值</summary>
    private string QuickRangeValueOf(string name)
        => _quickRanges.TryGetValue(name, out var value) ? UiDateRange.Normalize(value) : QuickRangeOf(name);

    /// <summary>「某月」当前选中的月份（yyyy-MM），没选过就是当月</summary>
    private string QuickMonthOf(string name)
        => _quickMonths.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : DateTime.Today.ToString("yyyy-MM");

    /// <summary>
    /// 把「快捷范围」写进列偏好并立刻按它填一次条件（多天范围会自动把该列切成范围查询）。
    /// 列设置与快捷查询条这两个入口都走这里，避免两处各算一套。
    /// </summary>
    private async Task SetColumnQuickRangeAsync(string name, string? code)
    {
        var normalized = UiDateRange.Normalize(code);
        SyncColumnPrefs();
        var pref = _columnPrefs.FirstOrDefault(p => string.Equals(p.Field, name, StringComparison.OrdinalIgnoreCase));
        if (pref is not null)
        {
            pref.QuickRange = normalized == UiDateRange.None ? null : normalized;
            if (normalized != UiDateRange.None && normalized != UiDateRange.Today)
            {
                // 近 7 天这类是多天区间，单日期模式只查一天，必须切成范围查询
                pref.DateMode = "range";
            }
        }

        _quickRanges[name] = normalized;
        ApplyQuickRange(name, normalized);

        SyncColumnPrefs();
        ApplyColumnPrefs();
        await SavePrefsAsync();
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>快捷查询条上换范围类型：只是本次查询的取数口径，一样记进列偏好，下次打开页面默认还是它</summary>
    private Task OnQuickRangeChangedAsync(string name, string? code) => SetColumnQuickRangeAsync(name, code);

    /// <summary>「某月」换月份：按新月份重算起止日期</summary>
    private async Task OnQuickMonthChangedAsync(string name, string? month)
    {
        _quickMonths[name] = month ?? string.Empty;
        _quickRanges[name] = UiDateRange.Month;
        ApplyQuickRange(name, UiDateRange.Month);
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 按范围类型把起止日期写进查询行的两个框（「无」= 清空这一列的条件）。
    /// 结束日期照旧由 <c>AppendQueryRowFilters</c> 按「含当天」加成半开区间。
    /// </summary>
    private void ApplyQuickRange(string name, string? code)
    {
        var normalized = UiDateRange.Normalize(code);
        if (normalized == UiDateRange.None)
        {
            _columnFilters.Remove(name);
            _columnFilterTo.Remove(name);
            PersistTabConditions();
            return;
        }

        var (from, to) = UiDateRange.Resolve(normalized, DateTime.Today, QuickMonthOf(name));
        if (string.IsNullOrWhiteSpace(from))
        {
            _columnFilters.Remove(name);
            _columnFilterTo.Remove(name);
        }
        else
        {
            _columnFilters[name] = from;
            if (UiDateRange.IsMultiDay(normalized) || normalized == UiDateRange.Today)
            {
                _columnFilterTo[name] = to;
            }
            else
            {
                _columnFilterTo.Remove(name);
            }
        }

        PersistTabConditions();
    }

    /// <summary>
    /// 打开页面时套用列设置里的默认快捷范围（只补没条件的列，用户已经填过/清过的列不动）。
    /// 没配过的列（绝大多数）这里是空操作，等于维持原来的「无」。
    /// </summary>
    private void ApplyDefaultQuickRanges()
    {
        foreach (var pref in _columnPrefs)
        {
            var range = UiDateRange.Normalize(pref.QuickRange);
            if (range == UiDateRange.None)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(ColumnFilterOf(pref.Field)) || !string.IsNullOrWhiteSpace(ColumnFilterToOf(pref.Field)))
            {
                continue;
            }

            if (UiDateRange.IsMultiDay(range))
            {
                pref.DateMode = "range";
            }

            _quickRanges[pref.Field] = range;
            ApplyQuickRange(pref.Field, range);
        }
    }

    /// <summary>查询行里某一列当前填的值</summary>
    private string ColumnFilterOf(string name) => _columnFilters.TryGetValue(name, out var value) ? value : string.Empty;

    /// <summary>日期范围查询的结束日期（空表示该侧不限制）</summary>
    private string ColumnFilterToOf(string name) => _columnFilterTo.TryGetValue(name, out var value) ? value : string.Empty;

    /// <summary>
    /// 查询行里这一列到底有没有条件：文本/下拉在 _columnFilters、日期段尾在 _columnFilterTo、
    /// 快捷查询条的下拉在 _enumFilters —— 三处都要看，否则同一列从不同入口设的条件会互相看不见。
    /// </summary>
    private bool HasColumnFilter(string name)
        => !string.IsNullOrWhiteSpace(ColumnFilterOf(name))
           || !string.IsNullOrWhiteSpace(ColumnFilterToOf(name))
           || !string.IsNullOrWhiteSpace(FilterValueOf(name));

    /// <summary>查询行输入时先把原文记下来（不触发查询），回车/失焦时再查</summary>
    private void SetColumnFilterText(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _columnFilters.Remove(name);
        }
        else
        {
            _columnFilters[name] = value.Trim();
        }

        // 只输入没查询时也要把条件记进现场：直接切走页签再回来，输入框里得还是刚才那串
        PersistTabConditions();
    }

    /// <summary>查询行某一列的值变化：清空即取消该条件，然后从第一页重查</summary>
    private async Task SetColumnFilterAsync(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _columnFilters.Remove(name);
        }
        else
        {
            _columnFilters[name] = value.Trim();
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 外部带进来的定位参数（消息通知、书签、其它页面跳转）：<c>?userCode=xxx&amp;status=1</c>。
    /// 参数名按「列字段名」匹配，命中就写进表头查询行并重新查一次；不认识的名字直接忽略，
    /// 不把无关键混进后端过滤条件。链接里的 <c>{字段}</c> 消息模板占位符由服务端渲染后替换成实际值。
    /// </summary>
    private Task<bool> ApplyDeepLinkFiltersAsync()
    {
        if (_allFields.Count == 0)
        {
            return Task.FromResult(false);
        }

        var query = new Uri(Navigation.Uri).Query;
        if (string.IsNullOrWhiteSpace(query) || query.Length <= 1)
        {
            return Task.FromResult(false);
        }

        var applied = false;
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace("+", " ")).Trim();
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace("+", " ")).Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            // 定位关键字：有些页面（租户审核等）只认 InitialKeyword，这里一并兼容
            if (string.Equals(key, "keyword", StringComparison.OrdinalIgnoreCase))
            {
                _keyword = value;
                applied = true;
                continue;
            }

            var field = _allFields.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                continue;
            }

            // 命中「模糊查询框绑定的列」（页面 SearchField / 第一个文本列）时填进模糊框，
            // 而不是塞进表头查询行——两者后端都会拼 like，但用户看到的是模糊框里的值。
            if (string.Equals(field.Name, FuzzyFieldName, StringComparison.OrdinalIgnoreCase))
            {
                _keyword = value;
                applied = true;
                continue;
            }

            _columnFilters[field.Name] = value;
            applied = true;
        }

        if (applied)
        {
            _pageIndex = 1;
            _restoredFromTabCache = false;
        }

        return Task.FromResult(applied);
    }

    /// <summary>日期范围查询：结束日期变化，清空即取消该侧限制，然后从第一页重查</summary>
    private async Task SetColumnFilterToAsync(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _columnFilterTo.Remove(name);
        }
        else
        {
            _columnFilterTo[name] = value.Trim();
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>查询行输入框里按回车立刻查询（不等失焦）</summary>
    private async Task OnColumnFilterKeyDownAsync(KeyboardEventArgs args)
    {
        if (!string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(args.Key, "NumpadEnter", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>整行查询行的显示开关（列设置底部）</summary>
    private async Task SetFilterRowVisibleAsync(bool visible)
    {
        _filterRowVisible = visible;
        if (!visible)
        {
            _columnFilters.Clear();
            _columnFilterTo.Clear();
            _pageIndex = 1;
            await LoadAsync();
        }

        await SavePrefsAsync();
        StateHasChanged();
    }

    /// <summary>设置创建时间的起始日期并重查</summary>
    private async Task SetCreatedFromAsync(string? from)
    {
        _createdFrom = string.IsNullOrWhiteSpace(from) ? null : from.Trim();
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>设置创建时间的结束日期并重查</summary>
    private async Task SetCreatedToAsync(string? to)
    {
        _createdTo = string.IsNullOrWhiteSpace(to) ? null : to.Trim();
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    private async Task ClearCreatedRangeAsync()
    {
        if (_createdFrom is null && _createdTo is null)
        {
            return;
        }

        _createdFrom = null;
        _createdTo = null;
        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 查询行 × 按钮上挂的 data 属性：`data-column-filter-clear="字段名"`。
    /// 老实现是「控件右侧另起一格的小 ×」，脚本与回归用例都按这个属性定位，改成框内 × 后属性位置不变。
    /// </summary>
    private static Dictionary<string, object> ClearButtonAttributes(string name)
        => new() { ["data-column-filter-clear"] = name };

    /// <summary>清掉某一列的查询条件（查询行里那个 × ），只影响这一列，不动其它列与关键字</summary>
    private async Task ClearColumnFilterAsync(string name)
    {
        var changed = _columnFilters.Remove(name);
        changed |= _columnFilterTo.Remove(name);
        // 快捷查询条的下拉把同一列的条件存在 _enumFilters 里，这里一并清，
        // 否则「表头 × 清完了、快捷条还留着值」，下次查询又把它带上。
        changed |= _enumFilters.Remove(name);
        if (!changed)
        {
            return;
        }

        _pageIndex = 1;
        await LoadAsync();
        StateHasChanged();
    }

    /// <summary>
    /// 把查询行与创建时间范围拼成接口条件。
    /// 条件类型按字段类型挑：文本=Like(1)、数字/下拉/布尔=等值(0)、日期=当天范围(RangeDate 17)。
    /// </summary>
    private void AppendQueryRowFilters(List<object> filters)
    {
        // 时间列的“日期范围”只有结束日期有值时也要能查到，所以从两个字典的并集里取列
        var names = _columnFilters.Keys
            .Union(_columnFilterTo.Keys, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var name in names)
        {
            var field = _allFields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            var mode = field is null ? "text" : FilterModeOf(field);
            var text = ColumnFilterOf(name).Trim();
            var textTo = ColumnFilterToOf(name).Trim();

            if (mode == "date" && DateModeOf(name) == "range")
            {
                if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(textTo))
                {
                    continue;
                }

                // 任一侧留空 = 该侧不限制；结束日期按“到当天结束”处理（+1 天开区间）
                var startText = string.IsNullOrWhiteSpace(text) ? "1900-01-01" : text;
                var endText = string.IsNullOrWhiteSpace(textTo) ? "2999-12-31" : textTo;
                if (DateTime.TryParse(startText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var startDay)
                    && DateTime.TryParse(endText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var endDay))
                {
                    AddFieldParam(filters, name, $"{startDay:yyyy-MM-dd HH:mm:ss}|{endDay.AddDays(1):yyyy-MM-dd HH:mm:ss}", 17);
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            switch (mode)
            {
                case "number":
                case "select":
                    AddFieldParam(filters, name, text, 0);
                    break;
                case "date":
                    if (DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
                    {
                        // 单日筛选 = [当天 00:00:00, 次日 00:00:00)
                        AddFieldParam(filters, name, $"{day:yyyy-MM-dd HH:mm:ss}|{day.AddDays(1):yyyy-MM-dd HH:mm:ss}", 17);
                    }
                    break;
                default:
                    AddFieldParam(filters, name, text, 1);
                    break;
            }
        }

        if (!AllowCreatedRange || (string.IsNullOrWhiteSpace(_createdFrom) && string.IsNullOrWhiteSpace(_createdTo)))
        {
            return;
        }

        var start = _createdFrom ?? "1900-01-01";
        var end = _createdTo ?? "2999-12-31";
        AddFieldParam(filters, "createdTime", $"{start} 00:00:00|{end} 23:59:59", 17);
    }

    /// <summary>拉某个数据字典类型的候选项（字典项 Value 当值、Name 当文本）；命中会话缓存时不发请求</summary>
    private async Task EnsureDictOptionsAsync(string? dictType)
    {
        var code = dictType?.Trim();
        if (string.IsNullOrWhiteSpace(code) || _dictOptions.ContainsKey(code!))
        {
            return;
        }

        // 正常情况下首帧的 EnsureQueryRowDictOptionsAsync 已经批量取过了，这里只兜“首帧之后才出现的新字典”
        if (!Dicts.Contains(code))
        {
            await Dicts.PrefetchAsync([code]);
        }

        _dictOptions[code!] = Dicts.Get(code).ToList();
    }

    /// <summary>
    /// 预取这一页要用到的数据字典：一次批量请求取齐（含查询行、表单、列设置里的所有 dict:编码），
    /// 之后刷新列表、重开表单都走会话缓存，不再请求接口
    /// </summary>
    private async Task EnsureQueryRowDictOptionsAsync()
    {
        var codes = _allFields.Concat(_formFields)
            .Select(field => field.DictType?.Trim())
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
        {
            return;
        }

        // 打开页签时一次取齐：/api/UiDict/Batch 只打一次，字典多的页面也是一次往返
        await Dicts.PrefetchAsync(codes);

        foreach (var code in codes)
        {
            if (!_dictOptions.ContainsKey(code))
            {
                _dictOptions[code] = Dicts.Get(code).ToList();
            }
        }
    }

    /// <summary>
    /// 字典维护页（字典类型 / 字典项）保存或删除后失效字典缓存
    /// </summary>
    /// <remarks>
    /// 不失效的话，刚改完的字典文案要重新登录（电路重建）才会出现在各页下拉里——
    /// 用户会以为“改了没生效”。这里连本组件的 <c>_dictOptions</c> 一起清掉，别的页签下次打开重新取。
    /// </remarks>
    private void ClearDictCacheIfDictionaryPage()
    {
        if (!string.Equals(Controller, "SysParam", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Controller, "SysParamType", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dicts.Clear();
        _dictOptions.Clear();
    }

    /// <summary>
    /// 把固定筛选条件编码成导出代理的 <c>filters</c> 串：<c>列=模式:值;列2=值2</c>
    /// </summary>
    private static string EncodeFixedFilter(string name, object? value)
        => value is UiInFilter set
            ? $"{name}=in:{set}"
            : $"{name}={Uri.EscapeDataString(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty)}";
}
