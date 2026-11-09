// EntityCrud（partial）：表单与行操作：新增/编辑弹窗、表单值读写、多选候选、保存/删除、详情弹窗、单元格格式化辅助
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
    /// <summary>开关类字段当前是否打开（表单值存字符串，true/false）</summary>
    private bool IsSwitchOn(string name)
        => FormValues.TryGetValue(name, out var value)
           && (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1");

    private void SetSwitch(string name, bool on) => FormValues[name] = on ? "true" : "false";

    /// <summary>读表单值（不存在时返回 null，供下拉/图标预览这类“非双向绑定”控件使用）</summary>
    private string? ValueOf(string name) => FormValues.TryGetValue(name, out var value) ? value : null;

    /// <summary>写表单值（下拉框走 onchange 手动赋值，避免 @bind 与 value 混用时取不到首帧值）</summary>
    private void SetValue(string name, string? value) => FormValues[name] = string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// 日期/时间控件的显示值：行数据里是 ISO 串（2026-11-03T00:00:00），
    /// 但 <c>input type="date"</c> 只认真 <c>yyyy-MM-dd</c>、<c>datetime-local</c> 只认 <c>yyyy-MM-ddTHH:mm</c>，
    /// 直接塞 ISO 串会被浏览器判成空值（这就是以前“有效期改不了/显示为空”的原因之一）。
    /// </summary>
    private string DateValueOf(string name, bool withTime)
    {
        var raw = ValueOf(name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        raw = raw.Trim();
        if (raw.Length >= 16 && raw.Contains('T'))
        {
            return withTime ? raw[..16] : raw[..10];
        }

        if (raw.Length >= 10 && raw.Contains('-'))
        {
            return raw[..10];
        }

        return System.DateTime.TryParse(raw, out var parsed)
            ? parsed.ToString(withTime ? "yyyy-MM-ddTHH:mm" : "yyyy-MM-dd")
            : string.Empty;
    }

    /// <summary>当前展开图标面板的字段名（同一时间只开一个，避免表单被撑得过长）</summary>
    private string? _iconBoardField;

    private bool IsIconBoardOpen(string name) => string.Equals(_iconBoardField, name, StringComparison.OrdinalIgnoreCase);

    private void ToggleIconBoard(string name)
        => _iconBoardField = IsIconBoardOpen(name) ? null : name;

    /// <summary>从图标面板里选一个：立刻回填表单值并收起面板</summary>
    private void PickIcon(string name, string iconClass)
    {
        SetValue(name, iconClass);
        _iconBoardField = null;
    }

    /// <summary>列长度上限（没有上限时返回 null，Razor 不会输出该属性）</summary>
    private static int? MaxLengthAttr(UiFieldDefinition field) => field.MaxLength > 0 ? field.MaxLength : null;

    /// <summary>密码类字段（编辑时留空代表不改密码）</summary>
    private static bool IsPasswordField(string name)
        => string.Equals(name, "password", StringComparison.OrdinalIgnoreCase);

    /// <summary>开关字段的默认值：只有“可见/启用”这类列默认打开</summary>
    private static bool DefaultSwitchOn(string name)
        => name.Contains("visible", StringComparison.OrdinalIgnoreCase)
           || name.Contains("enabled", StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<UiFieldDefinition> FormFieldList()
    {
        if (_formFields.Count > 0)
        {
            return VisibleFormFields(_formFields).ToList();
        }

        if (_fields.Count > 0)
        {
            return VisibleFormFields(_fields).ToList();
        }

        foreach (var field in _rows.FirstOrDefault() ?? new Dictionary<string, JsonElement>())
        {
            if (IsHidden(field.Key))
            {
                continue;
            }

            _formFields.Add(new UiFieldDefinition
            {
                Name = field.Key,
                Title = UiFieldCatalog.TitleOf(field.Key),
                Kind = UiFieldCatalog.GuessKind(field.Value),
                Options = UiFieldCatalog.ParseOptions(LabelOf(field.Key))
            });
        }

        return VisibleFormFields(_formFields).ToList();
    }

    /// <summary>
    /// 编辑弹窗里应该显示的字段：标了「仅编辑」（字段规格第 7 段写 edit）的字段在新增时不出现，
    /// 例如新增用户不填密码——密码由后端取「系统配置 / 平台配置」里的默认密码。
    /// </summary>
    private IEnumerable<UiFieldDefinition> VisibleFormFields(IEnumerable<UiFieldDefinition> fields)
    {
        return _editingId is null ? fields.Where(x => !x.EditOnly) : fields;
    }

    private async Task OpenFormAsync(Dictionary<string, JsonElement>? row)
    {
        FormValues.Clear();
        _multiTouched.Clear();
        _multiValues.Clear();
        _error = null;
        _editingId = row is null ? null : IdOf(row);
        _formOpen = true;

        // 每次打开新增/编辑弹窗都回到默认「交互关闭」勾选状态
        _formAutoClose = true;

        var fields = FormFieldList();
        foreach (var field in fields)
        {
            var value = row is not null && TryGet(row, field.Name, out var element)
                ? UiFieldCatalog.RawOf(element)
                : null;
            FormValues[field.Name] = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        // 左右结构（树 + 列表）页面：新增时把“当前选中的父节点”直接带进表单，
        // 用户不用再去上级下拉里找一遍（仍然可以改成别的上级）。
        if (row is null && FixedFilters is not null)
        {
            foreach (var pair in FixedFilters)
            {
                // 集合条件（顶级类型时列出所有下级）没有“单个上级”的含义，不能往表单里塞
                if (pair.Value is null or UiInFilter || !FormValues.ContainsKey(pair.Key) || !string.IsNullOrWhiteSpace(FormValues[pair.Key]))
                {
                    continue;
                }

                var fixedText = Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture);
                // 树上“顶级”这一行的 id 是 0（哨兵值），而下拉选项里只有真实实体 id，
                // 直接把 0 塞进 select 会让浏览器显示成第一项（看着像选错了类型），这里保持空值。
                var fixedField = fields.FirstOrDefault(x => string.Equals(x.Name, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (fixedText == "0" && fixedField is not null && fixedField.Source is not null)
                {
                    continue;
                }

                FormValues[pair.Key] = fixedText;
            }
        }

        // 开关类字段留空时给个默认值：可见/启用这类列默认打开，其余（系统内置、超级管理员）默认关闭，
        // 免得新建记录时被误标成“内置/超管”。
        foreach (var field in fields.Where(x => x.Kind == "switch" && string.IsNullOrWhiteSpace(FormValues[x.Name])))
        {
            FormValues[field.Name] = DefaultSwitchOn(field.Name) ? "true" : "false";
        }

        foreach (var field in fields.Where(x => x.Source is not null && (x.Kind == "multiselect" || x.Kind == "select")))
        {
            await EnsureMultiOptionsAsync(field);
        }

        // 表单里的字典下拉也要先取候选：查询行只在首帧预取过一次，而 dict:编码 的候选项是按列缓存，
        // 打开表单时不补这一步，弹窗里就只有一个空下拉（尤其首次进入某页直接点「编辑」时）。
        foreach (var field in fields.Where(x => x.Kind == "select" && !string.IsNullOrWhiteSpace(x.DictType)))
        {
            await EnsureDictOptionsAsync(field.DictType);
        }

        // 编辑时回填已选中的多选值：用户-角色这类关联不在列表接口的返回列里，必须单独查一次，
        // 否则弹窗里所有勾选框都是空的（用户以为角色没保存上）。
        // 只写 _multiValues、不写 _multiTouched：没动过的字段依旧不提交，后端按“不改关联”处理。
        if (row is not null && MultiValueProvider is not null)
        {
            var selected = await MultiValueProvider(row);
            foreach (var pair in selected)
            {
                if (pair.Value is null || pair.Value.Count == 0)
                {
                    continue;
                }

                _multiValues[pair.Key] = new HashSet<string>(pair.Value, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// 拉取 multiselect 的候选项（如角色列表）。用 pageSize=200 一次性取，够用且省一次交互。
    /// </summary>
    private async Task EnsureMultiOptionsAsync(UiFieldDefinition field)
    {
        if (_multiOptions.ContainsKey(field.Name))
        {
            return;
        }

        var parts = field.Source!.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var source = parts[0];
        var body = new Dictionary<string, object?>
        {
            ["pageIndex"] = 1,
            ["pageSize"] = 200,
            ["all"] = false,
            ["queryParams"] = new Dictionary<string, object?> { ["filedParams"] = BuildSourceFilters(field) }
        };

        var result = await Api.PostAsync<UiPagedResult<Dictionary<string, JsonElement>>>($"/api/{source}/List", body);
        var options = new List<KeyValuePair<string, string>>();
        if (result.Succeeded && result.Data?.Datas is not null)
        {
            foreach (var item in result.Data.Datas)
            {
                if (!TryGet(item, field.SourceValueField, out var idValue))
                {
                    continue;
                }

                var id = UiFieldCatalog.RawOf(idValue);
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var text = TryGet(item, field.SourceTextField, out var nameValue)
                    ? UiFieldCatalog.RawOf(nameValue)
                    : id;
                options.Add(new KeyValuePair<string, string>(id, string.IsNullOrWhiteSpace(text) ? id : text));
            }
        }

        _multiOptions[field.Name] = options;
    }

    /// <summary>
    /// 把下拉来源的过滤条件（如「上级菜单」只列菜单/页签）解析成接口过滤参数：
    /// 来源格式 <c>控制器:值字段:文本字段[:过滤字段=值|过滤字段!=值]</c>，
    /// 例如 <c>SysMenu:id:name:type!=2</c> 表示排除按钮（Type=2）。
    /// 等值用 ConditionalType.Equal(0)，不等用 NoEqual(10)。
    /// </summary>
    private static List<object> BuildSourceFilters(UiFieldDefinition field)
    {
        var filters = new List<object>();
        var parts = field.Source!.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 4)
        {
            return filters;
        }

        var raw = parts[3];
        var noEqual = raw.Contains("!=");
        var pair = raw.Split(noEqual ? "!=" : "=", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (pair.Length != 2)
        {
            return filters;
        }

        filters.Add(new Dictionary<string, object?>
        {
            ["filedName"] = pair[0],
            ["filedValue"] = pair[1],
            ["conditionalType"] = noEqual ? 10 : 0,
            ["isDesc"] = false
        });
        return filters;
    }

    private bool IsMultiChecked(string fieldName, string value)
        => _multiValues.TryGetValue(fieldName, out var values) && values.Contains(value);

    private void ToggleMulti(string fieldName, string value, bool picked)
    {
        _multiTouched.Add(fieldName);
        if (!_multiValues.TryGetValue(fieldName, out var values))
        {
            values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _multiValues[fieldName] = values;
        }

        if (picked)
        {
            values.Add(value);
        }
        else
        {
            values.Remove(value);
        }
    }

    private void CloseForm()
    {
        _formOpen = false;
        _editingId = null;
        _error = null;
    }

    private async Task SaveAsync()
    {
        _error = null;

        // 前端先做一次必填校验，省掉一次往返；后端仍会再校验一遍，这里只是让操作更顺手。
        // 编辑时密码不校验：留空表示“不改密码”（后端把 null 当保持原值）。
        var fields = FormFieldList();
        var missing = fields
            .Where(field => field.Required && field.Kind != "multiselect")
            .Where(field => _editingId is null || !IsPasswordField(field.Name))
            .Where(field =>
            {
                FormValues.TryGetValue(field.Name, out var text);
                return string.IsNullOrWhiteSpace(text);
            })
            .Select(field => field.Title)
            .ToList();
        if (missing.Count > 0)
        {
            _error = "请填写：" + string.Join("、", missing);
            return;
        }

        _saving = true;

        var payload = new Dictionary<string, object?>();
        foreach (var field in fields)
        {
            FormValues.TryGetValue(field.Name, out var text);
            if (field.Kind == "multiselect")
            {
                // 没动过就不提交（后端把 null 当“不改关联”；空数组则是“清空关联”）
                if (!_multiTouched.Contains(field.Name))
                {
                    continue;
                }

                var picked = _multiValues.TryGetValue(field.Name, out var values)
                    ? values.Select(v => decimal.TryParse(v, out var number) ? (object)number : v).ToList()
                    : new List<object>();
                payload[field.Name] = picked;
                continue;
            }

            var value = UiFieldCatalog.ToJsonValue(text, field.Kind);
            if (value is null && !field.Required)
            {
                continue;
            }

            payload[field.Name] = value;
        }

        var isEdit = !string.IsNullOrWhiteSpace(_editingId);
        if (isEdit)
        {
            payload[IdField] = decimal.TryParse(_editingId, out var id) ? id : _editingId;
        }

        var path = $"/api/{Controller}/{(isEdit ? UpdateAction : AddAction)}";
        try
        {
            var result = await Api.PostAsync<bool>(path, payload);
            if (!result.Succeeded)
            {
                _error = result.Message ?? "保存失败。";
                return;
            }

            // 「交互关闭」不勾选时留在弹窗里：用户接着改/接着加，不用每次重新点开
            if (_formAutoClose)
            {
                _formOpen = false;
                _editingId = null;
            }

            Toast.Success(isEdit ? "已更新。" : "已新增。");
            ClearDictCacheIfDictionaryPage();
            if (!isEdit)
            {
                // 新增的行按默认排序（主键倒序）落在第一页：停在原地会让人以为“没加成功”
                _pageIndex = 1;
            }

            // 等 200ms 再刷新：服务端刚提交的事务/缓存失效要先落地，否则查回来还是旧数据
            await DelayRefreshAsync();
            await LoadAsync();
            await AfterChanged.InvokeAsync();
        }
        catch (Exception ex)
        {
            // 请求超时或连接中断时也要把按钮解锁，否则界面会一直停在“保存中…”
            _error = "保存失败：" + ex.Message;
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task DeleteAsync(Dictionary<string, JsonElement> row)
    {
        // 删除是不可重复的操作：一个还没走完，第二次点击直接忽略（包括确认框还开着的时候）
        if (_deleting)
        {
            return;
        }

        var id = IdOf(row);
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        _deleting = true;
        try
        {
            // 删了就回不来：先弹框架弹窗确认一次（UiConfirmHost 渲染）。
            // 不再走「点一下删除、按钮变确认删除、再点一下」的两段式——按钮文案会变、容易连点误删，
            // 也没地方写“删除后不可恢复”这句最该说的话。
            var label = DeleteRowLabel(row);
            var accepted = await Confirm.AskAsync(new UiConfirmRequest
            {
                Title = "删除确认",
                Message = string.IsNullOrWhiteSpace(label)
                    ? "确定删除这条记录吗？删除后无法恢复。"
                    : $"确定删除「{label}」吗？删除后无法恢复。",
                ConfirmText = "删除",
                Danger = true
            });
            if (!accepted)
            {
                return;
            }

            var key = DeleteMode switch
            {
                "id" => "id",
                "mstId" => "mstId",
                _ => "ids"
            };
            object keyValue = decimal.TryParse(id, out var idNumber) ? idNumber : id;
            var value = DeleteMode == "ids" ? (object)new List<object> { keyValue } : keyValue;

            var result = await Api.PostAsync<bool>($"/api/{Controller}/{DeleteAction}", new Dictionary<string, object?> { [key] = value });
            if (result.Succeeded)
            {
                Toast.Success("已删除。");
                ClearDictCacheIfDictionaryPage();
            }
            else
            {
                // 失败原因由 UiApiClient 统一弹「接口报错」对话框（固定宽度、带消息ID），这里不再弹气泡，避免两条提示打架
            }

            if (result.Succeeded && _rows.Count <= 1 && _pageIndex > 1)
            {
                // 删掉的是当前页最后一行：留在这一页会看到空表格，退一页更符合预期
                _pageIndex--;
            }

            // 删完等 200ms 再刷新：删除事务提交、缓存失效都需要一点时间
            await DelayRefreshAsync();
            await LoadAsync();
            if (result.Succeeded)
            {
                await AfterChanged.InvokeAsync();
            }
        }
        finally
        {
            _deleting = false;
        }
    }

    /// <summary>删除确认弹窗里显示的记录名：取第一个非空单元格（一般是编码/名称），太长截断</summary>
    private string DeleteRowLabel(Dictionary<string, JsonElement> row)
    {
        foreach (var field in _fields)
        {
            var text = Cell(row, field)?.Trim();
            if (string.IsNullOrWhiteSpace(text) || string.Equals(text, "—", StringComparison.Ordinal))
            {
                continue;
            }

            return text.Length <= 40 ? text : text[..40] + "…";
        }

        return string.Empty;
    }

    /// <summary>该行是否允许删除：没配置按行规则时一律允许（保持其他页面的原行为）</summary>
    private bool IsRowDeletable(Dictionary<string, JsonElement> row)
    {
        return RowDeletable?.Invoke(row) ?? true;
    }

    private string? IdOf(Dictionary<string, JsonElement> row)
        => TryGet(row, IdField, out var value) ? UiFieldCatalog.RawOf(value) : null;

    /// <summary>
    /// 打开「详情」弹窗（只读）。创建人/修改人在库里有两种存法：
    /// 一种是直接存名字（<c>createdBy</c>/<c>updatedBy</c>，大多数实体是空串），
    /// 一种只存主键（<c>createdId</c>/<c>updatedId</c>）。后者需要翻译成名字，否则用户只看到一串数字。
    /// </summary>
    private async Task OpenDetailAsync(Dictionary<string, JsonElement> row)
    {
        _detailRow = row;
        _detailOpen = true;

        var ids = new List<decimal>();
        foreach (var pair in new[] { ("createdBy", "createdId"), ("updatedBy", "updatedId") })
        {
            if (!string.IsNullOrWhiteSpace(RawText(row, pair.Item1)))
            {
                continue;
            }

            if (decimal.TryParse(RawText(row, pair.Item2), out var id) && id > 0)
            {
                ids.Add(id);
            }
        }

        if (ids.Count == 0)
        {
            return;
        }

        _detailNamesLoading = true;
        StateHasChanged();
        await EnsureUserNamesAsync(ids);
        _detailNamesLoading = false;
        StateHasChanged();
    }

    private void CloseDetail()
    {
        _detailOpen = false;
        _detailRow = null;
    }

    /// <summary>
    /// 把用户主键翻译成名字并写进缓存。接口是用户表的通用能力（<c>/api/SysUser/Names</c>），
    /// 失败就静默放过——详情弹窗退化成显示主键值，不能因为翻译失败打不开。
    /// </summary>
    private async Task EnsureUserNamesAsync(IEnumerable<decimal> ids)
    {
        var missing = new List<object>();
        foreach (var id in ids.Distinct())
        {
            var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (UserNameCache.ContainsKey(key))
            {
                continue;
            }

            missing.Add(id);
        }

        if (missing.Count == 0)
        {
            return;
        }

        try
        {
            var result = await Api.PostAsync<Dictionary<string, string>>("/api/SysUser/Names",
                new Dictionary<string, object?> { ["ids"] = missing });
            if (!result.Succeeded || result.Data is null)
            {
                return;
            }

            foreach (var pair in result.Data)
            {
                UserNameCache[pair.Key] = pair.Value;
            }
        }
        catch (Exception)
        {
            // 翻译失败不影响详情展示
        }
    }

    private string FormatTime(Dictionary<string, JsonElement>? row, string field)
    {
        var text = RawText(row, field);
        if (string.IsNullOrWhiteSpace(text))
        {
            return "—";
        }

        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var time)
            ? time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            : text;
    }

    /// <summary>
    /// 优先用列表接口回填的名字字段（服务端按 CreatedId/UpdatedId 批量查好了昵称）；
    /// 名字为空时再看前端缓存（<c>/api/SysUser/Names</c> 兜底）；
    /// 主键为 0 / 空 / 查不到名字一律显示空白——绝不能把人名位置显示成一串 ID。
    /// </summary>
    private string FormatPerson(Dictionary<string, JsonElement>? row, string nameField, string idField)
    {
        var name = RawText(row, nameField);
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        var id = RawText(row, idField);
        if (string.IsNullOrWhiteSpace(id))
        {
            return string.Empty;
        }

        if (!decimal.TryParse(id, out var numeric) || numeric <= 0)
        {
            return string.Empty;
        }

        return UserNameCache.TryGetValue(numeric.ToString(System.Globalization.CultureInfo.InvariantCulture), out var resolved)
            ? resolved
            : string.Empty;
    }

    private static string? RawText(Dictionary<string, JsonElement>? row, string field)
    {
        if (row is null || string.IsNullOrWhiteSpace(field))
        {
            return null;
        }

        return TryGet(row, field, out var value) ? UiFieldCatalog.RawOf(value) : null;
    }

    private static bool TryGet(Dictionary<string, JsonElement> row, string name, out JsonElement value)
    {
        if (row.TryGetValue(name, out value))
        {
            return true;
        }

        foreach (var pair in row)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        return false;
    }
}
