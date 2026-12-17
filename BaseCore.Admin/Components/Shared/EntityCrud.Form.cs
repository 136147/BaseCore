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
    /// 字典项多到这个数量，表单里就换成可搜索下拉（<see cref="DictSelect"/>）而不是原生 select。
    /// 阈值 10 的依据：常见状态/类型字典都是个位数，原生下拉一眼能扫完；到十几项（如菜单打开方式、日志动作）
    /// 就开始需要滚动，中文名又没法用键盘定位，只能靠鼠标一行行找——计量单位 25 项就是这么被吐槽的。
    /// 项目规则（CLAUDE.md「表单下拉」一节）：新增字典时若预计超过 10 项，页面不用管，这个阈值会自动接管。
    /// </summary>
    private const int DictSearchThreshold = 10;

    /// <summary>取某个字段的字典候选项（Key = 字典 Value、Value = 字典 Name）；没声明 dict: 或没取到时返回 null</summary>
    private List<KeyValuePair<string, string>>? DictOptionsOf(UiFieldDefinition field)
        => string.IsNullOrWhiteSpace(field.DictType)
            ? null
            : (_dictOptions.TryGetValue(field.DictType!.Trim(), out var options) ? options : null);

    /// <summary>该字典字段是否用可搜索下拉渲染（项多到原生 select 不好用）</summary>
    private bool UseSearchableDict(UiFieldDefinition field)
        => DictOptionsOf(field) is { Count: > DictSearchThreshold };

    /// <summary>
    /// 手机号 / 邮箱列的即时校验错误（边输入边算，不用等点保存）：留空返回 null，格式不对返回给用户看的文案。
    /// </summary>
    private string? FieldError(UiFieldDefinition field)
        => UiFormValidation.Validate(field.Name, field.Title, ValueOf(field.Name));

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
                Title = MetaTitleOf(field.Key),
                Kind = UiFieldCatalog.GuessKind(field.Value),
                Options = UiFieldCatalog.ParseOptions(LabelOf(field.Key))
            });
        }

        return VisibleFormFields(_formFields).ToList();
    }

    /// <summary>
    /// 编辑弹窗里应该显示的字段：标了「仅编辑」（字段规格第 7 段写 edit）的字段在新增时不出现，
    /// 例如新增用户不填密码——密码由后端取「系统配置 / 平台配置」里的默认密码。
    /// 标了显示条件（第 9 段 <c>show:type=2</c>）的字段再按当前表单值过滤，例如「记录操作日志」只在按钮类型下出现。
    /// </summary>
    private IEnumerable<UiFieldDefinition> VisibleFormFields(IEnumerable<UiFieldDefinition> fields)
    {
        var editable = _editingId is null ? fields.Where(x => !x.EditOnly) : fields;
        return editable.Where(x => UiFieldCatalog.IsVisibleFor(x, FormValueOf));
    }

    /// <summary>
    /// 取表单当前值（供条件显示判断）。
    /// </summary>
    private string? FormValueOf(string name) => ValueOf(name);

    /// <summary>
    /// 顶部「新增」按钮：页面给了 <see cref="OnAddClick"/> 就交给页面（如打印模板跳设计器），
    /// 否则走内置的新增表单弹窗。文案见 <see cref="AddText"/>。
    /// </summary>
    private async Task OnAddButtonClickAsync()
    {
        if (OnAddClick.HasDelegate)
        {
            await OnAddClick.InvokeAsync();
            return;
        }

        await OpenFormAsync(null);
    }

    /// <summary>
    /// 以某一行为模板打开「新增」弹窗（操作列的「复制」用）。
    /// </summary>
    /// <remarks>
    /// 主键不继承（保存走的是「新增」接口，带上主键就变成覆盖源记录），可见字段按源行预填，
    /// 页面在 <paramref name="adjust"/> 里改编码、名称这类「不能和源记录一模一样」的字段。
    /// 列表里被打码的字段（如授权令牌）必须留空：掩码不是真实值，直接提交会把「******」存进库，
    /// 真实值由后端按提交的 copyFromId 从源记录继承。
    /// </remarks>
    /// <param name="row">源行（列表接口返回的那一条）</param>
    /// <param name="adjust">预填之后的页面级调整（新编码、名称加「-副本」等）</param>
    public async Task OpenCopyFormAsync(Dictionary<string, JsonElement> row, Action<Dictionary<string, string?>>? adjust = null)
    {
        await OpenFormAsync(row, asCopy: true);
        adjust?.Invoke(FormValues);
    }

    private async Task OpenFormAsync(Dictionary<string, JsonElement>? row, bool asCopy = false)
    {
        // 按行禁止编辑的行（按钮已经置灰）：从别处调进来也不打开表单，和服务层的拦截保持同一口径
        if (row is not null && !asCopy && !IsRowEditable(row))
        {
            return;
        }

        FormValues.Clear();
        _multiTouched.Clear();
        _multiValues.Clear();
        _error = null;
        _editingId = row is null || asCopy ? null : IdOf(row);
        // 来源主键要按数字带给后端（decimal?），不是行字符串
        _copyFromId = row is not null && asCopy && decimal.TryParse(IdOf(row), out var copyId) ? copyId : null;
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

        // 「列设置 → 编号规则」绑定的列：新增时自动取一个号填进去（编辑时保留原值，不消耗号码）。
        // 只填还空着的字段：页面用 FixedFilters 预置的上级/分类值不能被覆盖。
        if (row is null)
        {
            await FillAutoNumbersAsync(force: false);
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

        // 字段规格第 10 段 def:值 → 新建时的默认值（如物料计量单位默认 PCS、物料等级默认未分级）。
        // **必须排在字典候选取回之后**：弹窗在 _formOpen = true 时就先渲染过一轮，
        // 那时下拉还没有 option；如果提前把 "PCS" 写进 FormValues，浏览器在无匹配 option 时会把 select 的值清成空，
        // 之后 Blazor 只对“变化过的值”回写，界面就永远停在「—」上（看起来像默认值没生效）。
        // 只填还空着的字段：编辑/复制走的是库里的值或源行的值，不能被默认值盖掉；
        // 页面用 FixedFilters 预置的上级也不能盖。
        if (row is null)
        {
            foreach (var field in fields)
            {
                if (string.IsNullOrWhiteSpace(field.DefaultValue) || !string.IsNullOrWhiteSpace(FormValues[field.Name]))
                {
                    continue;
                }

                FormValues[field.Name] = field.DefaultValue;
            }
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

                // 复制时把源记录的关联也带过去：平时「没动过 = 不提交」，复制新增若同样不提交，
                // 新记录的角色/权限这类关联就全丢了（用户以为复制成功了，实际是个空壳）。
                if (asCopy)
                {
                    _multiTouched.Add(pair.Key);
                }
            }
        }
    }

    /// <summary>
    /// 把「列设置 → 编号规则」绑定到文本列上的号码取出来填进表单。
    /// </summary>
    /// <param name="force">
    /// false = 只填还空着的字段（打开新增弹窗时用：页面用 FixedFilters 预置的上级/分类值、以及地址栏带上来的值都不能被覆盖）；
    /// true = 已填的也重新取一次（「交互关闭」不勾选、新增保存成功后用：用户接着加下一条，
    /// 输入框里不能还是刚用掉的那个号码，否则下一条保存会撞唯一索引）。
    /// </param>
    private async Task FillAutoNumbersAsync(bool force)
    {
        // 只认文本列：列设置里也只允许给文本列绑规则，老偏好里残留的非文本绑定在这里兜住。
        foreach (var field in FormFieldList().Where(x => string.Equals(x.Kind, "text", StringComparison.OrdinalIgnoreCase)))
        {
            var ruleCode = NumberRuleOf(field.Name);
            if (string.IsNullOrWhiteSpace(ruleCode) || (!force && !string.IsNullOrWhiteSpace(ValueOf(field.Name))))
            {
                continue;
            }

            try
            {
                var generated = await Api.PostAsync<NumberSequenceOutDto>("/api/SysNumberRule/Generate", new Dictionary<string, object?>
                {
                    ["code"] = ruleCode,
                    ["count"] = 1
                });
                var number = generated.Data?.Numbers?.FirstOrDefault() ?? generated.Data?.StartNumber;
                if (generated.Succeeded && !string.IsNullOrWhiteSpace(number))
                {
                    SetValue(field.Name, number);
                }
                else
                {
                    Toast.Danger($"「{field.Title}」自动取号失败：{generated.Message ?? "流水号规则未返回号码"}");
                }
            }
            catch (Exception ex)
            {
                // 取号失败不阻塞新增：字段留空，用户自己填（必填时保存会提示）
                Toast.Danger($"「{field.Title}」自动取号失败：{ex.Message}");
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
        _copyFromId = null;
        _error = null;
    }

    /// <summary>该字段是否「留空 = 保持原值」（见 KeepEmptyFields；密码列始终如此）</summary>
    private bool KeepsEmptyField(string name)
        => IsPasswordField(name)
           || (KeepEmptyFields is { Length: > 0 } names
               && Array.Exists(names, item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)));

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

        // 邮箱 / 手机号这类列再走一遍格式校验：留空表示不填（这些列允许为空），填了才检查格式。
        // 规则按列名识别（见 UiFormValidation.RuleOf），所以各页面不用逐页写校验代码。
        var invalid = fields
            .Where(field => field.Kind is "text" or "textarea")
            .Select(field =>
            {
                FormValues.TryGetValue(field.Name, out var text);
                return UiFormValidation.Validate(field.Name, field.Title, text);
            })
            .Where(message => message is not null)
            .Select(message => message!)
            .ToList();
        if (invalid.Count > 0)
        {
            _error = string.Join("；", invalid);
            return;
        }

        _saving = true;

        var payload = new Dictionary<string, object?>();
        // 真正提交了值的列名：后端据此把「显式传上来的空串 / 0 / false」原样写库（见 __fields 查询参数），
        // 否则补丁更新会把它们当默认值跳过——「清空手机号」「数据范围选回随角色(0)」都保存不进去。
        var submitted = new List<string>();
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
                submitted.Add(field.Name);
                continue;
            }

            var value = UiFieldCatalog.ToJsonValue(text, field.Kind, field.Source);
            if (value is null && !field.Required)
            {
                // 文本字段「清空」要真的落库：更新是补丁语义，null 会被跳过、只有空串才会写库。
                // 密码/凭据这类「留空 = 沿用原值」的字段保持不提交（见 KeepEmptyFields）。
                if (field.Kind is "text" or "textarea" && !KeepsEmptyField(field.Name))
                {
                    payload[field.Name] = string.Empty;
                    submitted.Add(field.Name);
                }

                continue;
            }

            payload[field.Name] = value;
            submitted.Add(field.Name);
        }

        var isEdit = !string.IsNullOrWhiteSpace(_editingId);
        // 先记下这次改的是哪一行：下面「交互关闭」会把 _editingId 清空，刷新完就不知道该选回谁了
        var editedId = _editingId;
        if (isEdit)
        {
            payload[IdField] = decimal.TryParse(_editingId, out var id) ? id : _editingId;
        }
        else if (_copyFromId is > 0)
        {
            // 「复制」新增：把来源主键带给后端，它据此继承列表里不显示的字段（如接口令牌明文）
            payload["copyFromId"] = _copyFromId.Value;
        }

        var path = $"/api/{Controller}/{(isEdit ? UpdateAction : AddAction)}";
        if (isEdit && submitted.Count > 0)
        {
            // 把「表单里真正提交了值的列」告诉后端：更新是补丁语义，空串和 0/false 会被当默认值跳过，
            // 后端对这批列按提交值再写一次，这样任何网格页的「清空文本」「下拉选回默认项」都能落库。
            path += "?__fields=" + Uri.EscapeDataString(string.Join(',', submitted));
        }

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
            else if (!isEdit)
            {
                // 留在弹窗里继续新增：把「编号规则」绑定的列再取一次号。
                // 不重新取的话框里还是刚保存掉的那个号码，用户照着再存一次就会撞唯一索引；
                // 编辑时不能取号（要保留原值、也不该消耗号码），所以只在新增分支做。
                await FillAutoNumbersAsync(force: true);
            }

            Toast.Success(isEdit ? "已更新。" : "已新增。");
            ClearDictCacheIfDictionaryPage();
            if (!isEdit)
            {
                // 新增的行按默认排序（主键倒序）落在第一页：停在原地会让人以为“没加成功”
                _pageIndex = 1;
            }

            // 刷新完要选中哪一行，在刷新前定下来：
            //  · 编辑 → 选回刚才改的那一行（弹窗一关，用户要能一眼看到自己动的是哪条）；
            //  · 新增 → 清掉旧选中，让刷新后的「接选中」逻辑落到第一页第一行（主键倒序 = 新行）。
            // 两个分支都由 LoadAsync 里的 RestoreSelectionAsync 收口，这里不重复写选中代码。
            _selectedRowKey = isEdit ? editedId : null;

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

            // 删掉的正是当前选中行：选中一起作废，交给刷新后的「接选中」逻辑重新落点
            // （还在的行就选它、第一页选第一行、一行都不剩就通知父组件清空子表）
            if (string.Equals(_selectedRowKey, id, StringComparison.OrdinalIgnoreCase))
            {
                _selectedRowKey = null;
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

    /// <summary>该行是否允许编辑：没配置按行规则时一律允许（保持其他页面的原行为）</summary>
    private bool IsRowEditable(Dictionary<string, JsonElement> row)
    {
        return RowEditable?.Invoke(row) ?? true;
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

        // 字典列（动作 / 结果 / 渠道…）的中文文案来自 _dictOptions；页面首帧的批量预取可能还没回来，
        // 这时直接按原值算，详情里就会出现 preview 这种英文码，和列表上的「预览」对不上。
        // 先把本页所有 dict: 编码补进缓存，再算行文本。
        foreach (var field in _allFields.Where(x => !string.IsNullOrWhiteSpace(x.DictType)))
        {
            await EnsureDictOptionsAsync(field.DictType);
        }

        // 先按现有数据算一遍行，弹窗立刻可见；人名翻译完再重算一次（创建人/修改人从 ID 换成姓名）
        BuildDetailItems();
        StateHasChanged();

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
        await UiWait.AfterResponseAsync();
        _detailNamesLoading = false;
        BuildDetailItems();
        StateHasChanged();
    }

    private void CloseDetail()
    {
        _detailOpen = false;
        _detailRow = null;
        _detailItems = new List<DetailItem>();
    }

    /// <summary>详情弹窗里的一行：字段名（<c>data-detail</c>）、标题、展示文本、是否按长文本渲染</summary>
    private sealed record DetailItem(string Key, string Label, string Text, bool Long);

    /// <summary>详情弹窗的行（打开时算好，渲染直接复用）</summary>
    private List<DetailItem> _detailItems = new();

    /// <summary>这几列不放进「基本信息」：创建/修改的时间与人员统一放最后，按审计字段的格式渲染</summary>
    private static readonly HashSet<string> DetailAuditColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "createdTime", "updatedTime", "createdBy", "updatedBy", "createdId", "updatedId"
    };

    /// <summary>接口里带出来、但对排查没用的内部列：详情里不摊（否则每行都是 att1/num1/rowIndex 这类噪声）</summary>
    private static readonly HashSet<string> DetailSkipColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "isDeleted", "rowIndex", "salt", "version", "children",
        "att1", "att2", "att3", "num1", "num2", "num3", "date1", "date2", "date3"
    };

    /// <summary>JSON 还原时保留中文（默认编码器会把中文重新转成 \uXXXX，长报文就没法看了）</summary>
    private static readonly JsonSerializerOptions DetailJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>超过这个长度、或带换行的值按长文本渲染（等宽 + 定高滚动 + 复制）</summary>
    private const int DetailLongTextThreshold = 120;

    /// <summary>
    /// 组装详情弹窗的内容：页面声明的列（含列设置里被隐藏的）按列顺序在前，
    /// 接口额外返回、表格里没声明的字段（如打印参数 JSON、完整地址、堆栈）排在后面，
    /// 最后是审计字段。长文本一律定高滚动——日志里的报文/参数动辄几千字符，直接铺开会把弹窗顶穿。
    /// </summary>
    private void BuildDetailItems()
    {
        _detailItems = new List<DetailItem>();
        var row = _detailRow;
        if (row is null)
        {
            return;
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in _allFields)
        {
            if (!used.Add(field.Name) || DetailAuditColumns.Contains(field.Name) || HiddenInDetail(field.Name))
            {
                continue;
            }

            // Cell 与列表单元格同一套格式化：字典列出中文、日期列按列设置、页面自定义格式也都生效
            AddDetailItem(field.Name, TitleOf(field), Cell(row, field));
        }

        // 页面声明的「仅详情字段」（name|标题）：表格里不占列，详情里要用中文名看到。
        // 不走下面那段未声明字段的循环——那段给的是英文原名。
        foreach (var spec in DetailFields)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                continue;
            }

            var parts = spec.Split('|');
            var name = parts[0].Trim();
            if (name.Length == 0 || HiddenInDetail(name) || !used.Add(name))
            {
                continue;
            }

            if (!TryGet(row, name, out var value))
            {
                continue;
            }

            var label = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1].Trim() : MetaTitleOf(name);
            AddDetailItem(name, label, TextOfValue(value));
        }

        // 表格没声明的字段：日志页刻意不把 params / 报文 / 完整地址摊进列，详情里必须能看到。
        // 字典序不重排，保持接口返回顺序（JsonElement 字典按 JSON 属性顺序），排查时和接口响应对得上。
        //
        // 公共内部列（id / mstId / tenantId / orgId / 审计与 att/num/date 扩展列）一律不摊：
        // 它们是雪花主键和租户编码，对看详情的使用者没有意义（参数/报文/堆栈照旧显示，
        // 那些列不在 InternalColumns 里）。页面想把业务列（如平台页的「归属」）显示出来，
        // 只要在列规格里声明它——声明过的列走上面那段循环，不受这里影响。
        var undeclared = DetailShowUndeclared
            ? (IEnumerable<KeyValuePair<string, JsonElement>>)row
            : Array.Empty<KeyValuePair<string, JsonElement>>();
        foreach (var pair in undeclared)
        {
            if (DetailAuditColumns.Contains(pair.Key) || DetailSkipColumns.Contains(pair.Key)
                || HiddenInDetail(pair.Key) || UiFieldCatalog.IsInternal(pair.Key))
            {
                continue;
            }

            var text = TextOfValue(pair.Value);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            // actionText / resultText / statusText 这种「服务端算好的文案列」：页面的原始列
            // （action/result/status）已经在上面显示过，详情里再来一遍只是重复。
            // 两种判据都认：原始列名在已展示集合里；或者这行文案与已展示的某个值一模一样
            //（打印日志的 resultText 对应的是 success 列，基名对不上，只能比文本）。
            if (pair.Key.EndsWith("Text", StringComparison.OrdinalIgnoreCase) && pair.Key.Length > 4)
            {
                var baseName = pair.Key[..^4];
                if (used.Contains(baseName)
                    || _detailItems.Any(x => string.Equals(x.Text, text, StringComparison.Ordinal)))
                {
                    continue;
                }
            }

            if (!used.Add(pair.Key))
            {
                continue;
            }

            AddDetailItem(pair.Key, MetaTitleOf(pair.Key), text);
        }

        AddAuditDetailItem("createdTime", TitleOfName("createdTime", "创建时间"), FormatTime(row, "createdTime"));
        AddAuditPersonDetailItem("createdBy", TitleOfName("createdBy", "创建人"), FormatPerson(row, "createdBy", "createdId"));
        AddAuditPersonDetailItem("updatedBy", TitleOfName("updatedBy", "修改人"), FormatPerson(row, "updatedBy", "updatedId"));
        AddAuditDetailItem("updatedTime", TitleOfName("updatedTime", "修改时间"), FormatTime(row, "updatedTime"));
    }

    /// <summary>页面声明过这一列就用页面标题（可能是用户在列设置里改过的），否则用内置中文名</summary>
    private string TitleOfName(string name, string fallback)
    {
        var field = _allFields.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return field is not null ? TitleOf(field) : fallback;
    }

    /// <summary>页面用 <see cref="DetailHidden"/> 点名「详情里不要」的字段（业务重复列，不是内部列）</summary>
    private bool HiddenInDetail(string name)
        => DetailHidden.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

    private void AddAuditDetailItem(string key, string label, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "—")
        {
            return;
        }

        AddDetailItem(key, label, text);
    }

    /// <summary>
    /// 创建人 / 修改人这两行**始终出现**：解析不到名字（历史数据只留了主键、账号已被删）时显示「—」，
    /// 而不是整行消失。同一个弹窗里有的行有审计人、有的行没有，看起来就像功能缺失。
    /// </summary>
    private void AddAuditPersonDetailItem(string key, string label, string text)
        => AddDetailItem(key, label, string.IsNullOrWhiteSpace(text) ? "—" : text);

    private void AddDetailItem(string key, string label, string text)
    {
        // 布尔列在接口里就是 true/false（JsonElement 的 ToString() 给出 True/False），
        // 表格里靠字典显示成中文，详情没有字典可用，这里统一成 是/否——
        // 否则「是否启用」「渠道位标记」这类字段在详情里全是英文 True/False。
        var readable = text switch
        {
            "True" or "true" => "是",
            "False" or "false" => "否",
            _ => text
        };

        var value = string.IsNullOrEmpty(readable) ? "—" : PrettyJson(readable);
        var isLong = value.Length > DetailLongTextThreshold || value.Contains('\n', StringComparison.Ordinal);
        _detailItems.Add(new DetailItem(key, label, value, isLong));
    }

    /// <summary>
    /// JSON 字符串还原成缩进文本：打印参数、消息参数这类字段库里存的是 <c>{"\u6807\u9898":…}</c>，
    /// 直接显示就是一串转义；解析后重新序列化既解开 \uXXXX，也换行缩进，长参数才看得出结构。
    /// 不是合法 JSON 一律原样返回（解析失败不能吞掉内容）。
    /// </summary>
    private static string PrettyJson(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length < 2 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return text;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            return JsonSerializer.Serialize(doc.RootElement, DetailJsonOptions);
        }
        catch (JsonException)
        {
            return text;
        }
    }

    /// <summary>把 JsonElement 还原成可读文本：字符串原样（JSON 文本保留换行）、对象/数组取原始 JSON</summary>
    private static string TextOfValue(JsonElement value)
        => value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Object or JsonValueKind.Array => value.GetRawText(),
            _ => value.ToString()
        };

    /// <summary>
    /// 复制长文本：走 layout.js 的 <c>bcDetail.copy</c>（Clipboard API，失败退回隐藏 textarea）。
    /// 非 https / 浏览器禁写剪贴板时明确提示手选，不要静默失败。
    /// </summary>
    private async Task CopyDetailAsync(string text)
    {
        try
        {
            if (await JS.InvokeAsync<bool>("bcDetail.copy", text))
            {
                Toast.Success("已复制。");
                return;
            }
        }
        catch (Exception)
        {
            // JS 还没加载 / 组件已销毁：走下面的提示
        }

        Toast.Danger("浏览器不允许自动复制，请手动选中内容后复制。");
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
