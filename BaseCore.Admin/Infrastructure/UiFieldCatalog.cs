using System.Text.Json;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 通用表格/表单的“字段”描述：标题、控件类型、候选值、是否必填。
    /// </summary>
    public sealed class UiFieldDefinition
    {
        /// <summary>JSON 属性名（camelCase）</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>界面标题</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>控件类型：text/number/bool/date/datetime/textarea/select/password</summary>
        public string Kind { get; init; } = "text";

        /// <summary>是否必填</summary>
        public bool Required { get; init; }

        /// <summary>
        /// 只在“编辑”时显示的字段（规格第 7 段写 <c>edit</c>）。
        /// 典型用法：新增用户时密码由系统取「默认密码」，编辑时才允许改密码。
        /// </summary>
        public bool EditOnly { get; init; }

        /// <summary>候选值（值 → 显示文本），用于 bool/select 与只读展示</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Options { get; init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>
        /// 候选项来源（仅 multiselect 用）：形如 <c>SysRole</c>、<c>SysRole:id:name</c>，
        /// 表示到 <c>/api/{Controller}/List</c> 拉候选项，取值列/显示列默认 id/name。
        /// </summary>
        public string? Source { get; init; }

        /// <summary>
        /// 数据字典类型编码（规格第 8 段写 <c>dict:USER_STATUS</c>）。
        /// 有值时查询行的下拉候选项取字典项，而不是页面手写的 <see cref="Options"/>，
        /// 这样“状态”这类列筛出来的一定是字典里维护的那几个值。
        /// </summary>
        public string? DictType { get; init; }

        /// <summary>
        /// 显示条件（规格第 9 段写 <c>show:type=2</c>）：只有另一个字段的当前取值命中时，这个字段才出现在表单里。
        /// </summary>
        /// <remarks>
        /// 典型用法：菜单的「记录操作日志」只对按钮（<c>type=2</c>）且非查询按钮（<c>permissionCode!=*:list</c>）有意义，
        /// 菜单/页签与查询按钮上都不该出现这一格。多个条件用 <c>&amp;</c> 连接，全都要满足。
        /// </remarks>
        public string? ShowWhenField { get; init; }

        /// <summary>显示条件允许的取值（逗号分隔已拆开；空表示无限制）</summary>
        public IReadOnlyList<string> ShowWhenValues { get; init; } = Array.Empty<string>();

        /// <summary>
        /// 新建时的默认值（规格第 10 段写 <c>def:PCS</c>）。
        /// </summary>
        /// <remarks>
        /// 只作用于「新增」弹窗：编辑时用库里已有的值，复制时用源行的值。
        /// 值的写法与控件提交的值一致（select 写字典 Value，如计量单位写 <c>PCS</c>），不是显示文案。
        /// 服务端仍要自己兜底（如 <c>PlatMaterialService.Normalize</c> 里补 PCS）：
        /// 走接口直接调用的地方不经过这张表单。
        /// </remarks>
        public string? DefaultValue { get; init; }

        /// <summary>
        /// 输入长度上限（来自实体列长度，0 表示未声明）；前端据此生成 maxlength，避免数据库 22001 原文透出。
        /// </summary>
        public int MaxLength { get; init; }

        /// <summary>来源接口的取值列</summary>
        public string SourceValueField => SourceParts.Length > 1 ? SourceParts[1] : "id";

        /// <summary>来源接口的显示列</summary>
        public string SourceTextField => SourceParts.Length > 2 ? SourceParts[2] : "name";

        private string[] SourceParts => (Source ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// 字段目录：字段规格解析、隐藏列判定、常用列的中文标题、值的格式化。
    /// </summary>
    /// <remarks>
    /// 设计取舍：界面不引用框架模型程序集，字段就靠“接口返回的 JSON 键 + 少量规格”推导，
    /// 这样实体加列后列表页自动多一列，不用每加一个字段就改一次界面。
    /// </remarks>
    public static class UiFieldCatalog
    {
        /// <summary>永远不上表格/表单的公共列</summary>
        private static readonly HashSet<string> InternalColumns = new(StringComparer.OrdinalIgnoreCase)
        {
            "id", "tenantId", "orgId", "isDeleted", "createdId", "updatedId", "createdTime", "updatedTime",
            "rowIndex", "att1", "att2", "att3", "num1", "num2", "num3", "date1", "date2", "date3",
            "createdUser", "updatedUser", "children", "mstId", "version", "salt"
        };

        /// <summary>常用列的中文标题（没有登记的列直接显示原名）</summary>
        private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
        {
            ["userCode"] = "账号",
            ["userName"] = "姓名",
            ["nickName"] = "昵称",
            ["email"] = "邮箱",
            ["phone"] = "手机号",
            ["password"] = "密码",
            ["status"] = "状态",
            ["userType"] = "用户类型",
            ["gender"] = "性别",
            ["code"] = "编码",
            ["name"] = "名称",
            ["title"] = "标题",
            ["permissionCode"] = "权限码",
            ["path"] = "路由",
            ["icon"] = "图标",
            ["type"] = "类型",
            ["isVisible"] = "是否可见",
            ["isEnabled"] = "是否启用",
            ["isSuperAdmin"] = "超级管理员",
            ["isCustom"] = "自定义",
            ["orderNo"] = "排序",
            ["description"] = "描述",
            ["remark"] = "备注",
            ["url"] = "地址",
            ["value"] = "值",
            ["prefix"] = "前缀",
            ["codePrefix"] = "编码前缀",
            ["sequenceDigit"] = "位数",
            ["resetType"] = "重置方式",
            ["currentValue"] = "当前值",
            ["orgCode"] = "组织编码",
            ["orgName"] = "组织名称",
            ["parentId"] = "上级",
            ["tenantCode"] = "租户编码",
            ["tenantName"] = "租户名称",
            ["dbConnectionString"] = "数据库连接",
            ["roleName"] = "角色名称",
            ["roleCode"] = "角色编码",
            ["menuId"] = "菜单",
            ["roleId"] = "角色",
            ["userId"] = "用户",
            ["fileKey"] = "文件键",
            ["fileName"] = "文件名",
            ["fileSize"] = "大小",
            ["extension"] = "扩展名",
            ["bizType"] = "业务类型",
            ["bizId"] = "业务标识",
            ["isPublic"] = "是否公开",
            ["provider"] = "存储方式",
            ["storageProvider"] = "存储方式",
            ["bucket"] = "存储桶",
            ["originalName"] = "原始文件名",
            ["contentType"] = "内容类型",
            ["sha256"] = "SHA256",
            ["size"] = "字节大小",
            ["fieldName"] = "字段名",
            ["displayName"] = "显示名",
            ["fieldType"] = "字段类型",
            ["columnWidth"] = "列宽",
            ["isRequired"] = "必填",
            ["expiresTime"] = "过期时间",
            ["loginTime"] = "登录时间",
            ["loginIp"] = "登录 IP",
            ["deviceType"] = "设备类型",
            // 日志类实体里「表格放不下、只在详情弹窗出现」的字段，给个中文名，别让详情里冒出 camelCase
            ["module"] = "模块",
            ["bizModule"] = "业务模块",
            ["controller"] = "接口控制器",
            ["action"] = "动作方法",
            ["actionName"] = "动作名称",
            ["apiPath"] = "接口路径",
            ["httpMethod"] = "请求方法",
            ["method"] = "请求方法",
            ["targetId"] = "目标记录主键",
            ["operatorCode"] = "操作人账号",
            ["operatorName"] = "操作人名称",
            ["operatedTime"] = "操作时间",
            ["isPlatform"] = "平台操作",
            ["isSuccess"] = "是否成功",
            ["statusCode"] = "状态码",
            ["durationMs"] = "耗时（毫秒）",
            ["errorMessage"] = "失败原因",
            ["requestSummary"] = "请求参数摘要",
            ["requestParams"] = "请求参数",
            ["fullUrl"] = "完整地址",
            ["params"] = "参数",
            ["message"] = "说明",
            ["taskNo"] = "任务号",
            ["templateId"] = "模板 ID",
            ["templateCode"] = "模板编码",
            ["templateTitle"] = "模板名称",
            ["templateName"] = "模板名称",
            ["copies"] = "份数",
            ["source"] = "来源",
            ["success"] = "结果",
            ["messageId"] = "消息 ID",
            ["channel"] = "渠道",
            ["senderName"] = "发送人",
            ["receiverName"] = "接收人",
            ["receiverAddress"] = "接收地址",
            ["lastError"] = "错误信息",
            ["retryCount"] = "重试次数",
            ["nextRetryTime"] = "下次重试",
            ["externalId"] = "外部编号",
            ["jobId"] = "任务 ID",
            ["jobCode"] = "任务编码",
            ["jobName"] = "任务名称",
            ["core"] = "业务核心",
            ["triggerType"] = "触发方式",
            ["startTime"] = "开始时间",
            ["endTime"] = "结束时间",
            ["ruleCode"] = "规则编码",
            ["startNumber"] = "起始号码",
            ["endNumber"] = "结束号码",
            ["nums"] = "生成数量",
            ["tokenCode"] = "令牌编码",
            ["tokenName"] = "令牌名称",
            ["id"] = "主键",
            ["tenantId"] = "租户",
            ["orgId"] = "组织"
        };

        /// <summary>是否为内部列（不上表格、不进表单）</summary>
        public static bool IsInternal(string name) => InternalColumns.Contains(name);

        /// <summary>取标题：优先用页面显式规格，其次内置中文，最后原文</summary>
        public static string TitleOf(string name) => Titles.TryGetValue(name, out var title) ? title : name;

        /// <summary>
        /// 列表里「日期+时间」的默认显示格式。只有用户没在列设置里改过才用它——
        /// 需求要的是秒级时间（2026-11-06 21:17:35），不是分钟。
        /// </summary>
        public const string DefaultDateTimeFormat = "yyyy-MM-dd HH:mm:ss";

        /// <summary>列表里纯日期列的默认显示格式（kind=date，值形如 2026-11-06）</summary>
        public const string DefaultDateFormat = "yyyy-MM-dd";

        /// <summary>把 JSON 值渲染成只读文本</summary>
        /// <param name="dateFormat">
        /// 用户给这一列设置的时间格式；为空表示按默认（日期列 <c>yyyy-MM-dd</c>、日期时间列 <see cref="DefaultDateTimeFormat"/>）。
        /// </param>
        public static string Format(UiFieldDefinition? field, JsonElement value, string? dateFormat = null)
        {
            var raw = RawOf(value);
            if (raw is null)
            {
                return "—";
            }

            if (field is not null)
            {
                var hit = field.Options.FirstOrDefault(x => string.Equals(x.Key, raw, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(hit.Key))
                {
                    return hit.Value;
                }
            }

            if (value.ValueKind == JsonValueKind.True)
            {
                return "是";
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return "否";
            }

            if (value.ValueKind == JsonValueKind.String && DateTime.TryParse(raw, out var time) && raw.Contains('-'))
            {
                var custom = dateFormat?.Trim();
                if (!string.IsNullOrEmpty(custom))
                {
                    // 老偏好里可能存了「qqq/@@@」这种占位符都没有的格式（.NET 不抛异常、原样输出），
                    // 这时退回默认格式，别让整列显示成垃圾串
                    try
                    {
                        var text = time.ToString(custom);
                        if (!string.IsNullOrWhiteSpace(text) && text.Any(char.IsDigit))
                        {
                            return text;
                        }
                    }
                    catch (FormatException)
                    {
                        // 落到下面的默认格式
                    }

                    return time.ToString(DefaultDateTimeFormat);
                }

                // 只到日的字段（yyyy-MM-dd）别被塞进 00:00:00，那会让“日期”列看起来像“日期时间”列
                var format = raw.Length <= 10 ? DefaultDateFormat : DefaultDateTimeFormat;

                try
                {
                    return time.ToString(format);
                }
                catch (FormatException)
                {
                    // 理论不会发生（内置格式），兜底防止整张表报错
                    return time.ToString(DefaultDateTimeFormat);
                }
            }

            return raw;
        }

        /// <summary>把 JSON 值渲染成可编辑的字符串</summary>
        public static string? RawOf(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => value.GetString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => value.GetRawText(),
                _ => value.GetRawText()
            };
        }

        /// <summary>来源下拉声明里的「值字段」（<c>控制器:值字段:文本字段[:过滤]</c>），缺省 <c>id</c></summary>
        public static string SourceValueFieldOf(string? source)
        {
            var parts = source?.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts is { Length: >= 2 } && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1] : "id";
        }

        /// <summary>把表单里的字符串还原成 JSON 值（数字/布尔/null 分别还原）</summary>
        /// <param name="text">表单里当前填的值</param>
        /// <param name="kind">字段类型（text / select / number / bool…）</param>
        /// <param name="source">
        /// 来源下拉声明（<c>控制器:值字段:文本字段[:过滤]</c>）。值字段是 <c>id</c> 时按数字提交（雪花主键 → decimal 列），
        /// 取 code / name 这类业务字段时一律按字符串提交（见 select 分支）。
        /// </param>
        public static object? ToJsonValue(string? text, string kind, string? source = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            switch (kind)
            {
                case "bool":
                case "switch":
                    return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1" || text == "是";
                case "number":
                    return decimal.TryParse(text, out var number) ? number : text;
                case "select":
                    // 下拉框的取值多半是枚举数字（0=未审核…），后端枚举不接受数字字符串，这里还原成数字；
                    // 不是数字的选择（如编码类）仍按字符串提交。
                    // 例外一：数据字典里「值就是 true/false」的下拉（如启用状态 ENABLE_STATUS）要还原成布尔，
                    // 否则 bool 列收到字符串 "false" 会绑定失败，表现就是「选了停用、保存后没变」。
                    // 例外二：来源下拉（如 PlatMaterialIndustry:code:name）只有值字段是 id 时才是数字主键；
                    // 取 code / name 时是业务编码，而编码本身可能全是数字（"0012"），把它数字化会让
                    // string 列直接绑定失败 —— 线上报错
                    // $.industryCode: The JSON value could not be converted to System.String 就是这里来的。
                    if (!string.IsNullOrWhiteSpace(source))
                    {
                        return string.Equals(SourceValueFieldOf(source), "id", StringComparison.OrdinalIgnoreCase)
                               && decimal.TryParse(text, out var referenceId)
                            ? referenceId
                            : text;
                    }

                    if (bool.TryParse(text, out var flag))
                    {
                        return flag;
                    }

                    return decimal.TryParse(text, out var option) ? option : text;
                default:
                    return text;
            }
        }

        /// <summary>从普通文本猜控件类型（列表返回后用于自动生成表单）</summary>
        public static string GuessKind(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False => "bool",
            JsonValueKind.Number => "number",
            _ => "text"
        };

        /// <summary>
        /// 解析页面传来的字段规格：<c>name|标题|kind|1=正常,2=禁用|required|来源||||dict:编码</c>。
        /// 只有 name 必填，其余可省略；来源只对 multiselect 有意义（如 <c>SysRole:id:name</c>）。
        /// 第 7 段写 <c>edit</c> = 仅编辑时显示，第 8 段 <c>dict:编码</c> = 候选取数据字典，
        /// 第 9 段 <c>show:字段=值</c> = 条件显示，第 10 段 <c>def:值</c> = 新建时的默认值。
        /// </summary>
        public static UiFieldDefinition? Parse(string? spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                return null;
            }

            var parts = spec.Split('|');
            var name = parts[0].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var title = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1].Trim() : TitleOf(name);
            var kind = parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2].Trim().ToLowerInvariant() : "text";
            var options = parts.Length > 3 ? ParseOptions(parts[3]) : new List<KeyValuePair<string, string>>();
            var required = parts.Length > 4 && string.Equals(parts[4].Trim(), "required", StringComparison.OrdinalIgnoreCase);
            var source = parts.Length > 5 && !string.IsNullOrWhiteSpace(parts[5]) ? parts[5].Trim() : null;
            // 第 7 段：edit → 只在编辑弹窗显示（新增时隐藏，由后端补默认值）
            var editOnly = parts.Length > 6 && string.Equals(parts[6].Trim(), "edit", StringComparison.OrdinalIgnoreCase);
            // 第 8 段：dict:字典编码 → 查询行的下拉候选项改由数据字典提供
            var dictPart = parts.Length > 7 ? parts[7].Trim() : string.Empty;
            var dictType = dictPart.StartsWith("dict:", StringComparison.OrdinalIgnoreCase)
                ? dictPart[5..].Trim()
                : null;
            // 第 9 段：show:字段=值1,值2 → 条件显示（如 show:type=2 只在按钮类型下出现）
            var showPart = parts.Length > 8 ? parts[8].Trim() : string.Empty;
            string? showField = null;
            var showValues = new List<string>();
            if (showPart.StartsWith("show:", StringComparison.OrdinalIgnoreCase))
            {
                var body = showPart[5..];
                var equalIndex = body.IndexOf('=');
                if (equalIndex > 0)
                {
                    showField = body[..equalIndex].Trim();
                    showValues = body[(equalIndex + 1)..]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .ToList();
                }
            }

            // 第 10 段：def:值 → 新建时的默认值（编辑/复制不覆盖）
            var defaultPart = parts.Length > 9 ? parts[9].Trim() : string.Empty;
            var defaultValue = defaultPart.StartsWith("def:", StringComparison.OrdinalIgnoreCase)
                ? defaultPart[4..].Trim()
                : null;

            return new UiFieldDefinition
            {
                Name = name,
                Title = title,
                Kind = kind,
                Options = options,
                Required = required,
                Source = source,
                EditOnly = editOnly,
                DictType = string.IsNullOrWhiteSpace(dictType) ? null : dictType,
                ShowWhenField = string.IsNullOrWhiteSpace(showField) ? null : showField,
                ShowWhenValues = showValues,
                DefaultValue = string.IsNullOrEmpty(defaultValue) ? null : defaultValue
            };
        }

        /// <summary>
        /// 判断条件显示字段是否应当出现：无条件 → true；有值命中（忽略大小写）→ true。
        /// </summary>
        /// <param name="field">字段定义</param>
        /// <param name="valueOf">按字段名取当前表单值（找不到返回 null）</param>
        public static bool IsVisibleFor(UiFieldDefinition field, Func<string, string?> valueOf)
        {
            if (string.IsNullOrWhiteSpace(field.ShowWhenField))
            {
                return true;
            }

            var current = valueOf(field.ShowWhenField) ?? string.Empty;
            return field.ShowWhenValues.Any(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>解析候选值：<c>1=正常,2=禁用</c></summary>
        public static List<KeyValuePair<string, string>> ParseOptions(string? text)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return result;
            }

            foreach (var pair in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var index = pair.IndexOf('=');
                if (index <= 0)
                {
                    continue;
                }

                result.Add(new KeyValuePair<string, string>(pair[..index].Trim(), pair[(index + 1)..].Trim()));
            }

            return result;
        }
    }
}
