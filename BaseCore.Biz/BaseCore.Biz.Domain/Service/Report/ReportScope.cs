using BaseCore.DBCore.Model;
using System.Globalization;
using System.Text.Json;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表行级/列级权限：规则都是 JSON 数组，随报表存在 <c>SYS_REPORT.RowScopeDef</c> /
/// <c>SYS_REPORT.ColumnScopeDef</c>，运行时在数据取回后按当前登录用户过滤。
/// </summary>
/// <remarks>
/// <para>为什么在内存里过滤而不是拼进 SQL：数据集允许外部库/HTTP，拼 SQL 既覆盖不到 HTTP
/// 又会引入注入面；报表本身已有行数上限（默认 1000、最多 50000），内存过滤代价可控。</para>
/// <para>安全口径是 fail-closed：规则里引用的字段/来源解析不出来时，直接过滤掉全部行，
/// 宁可让用户看不到数据，也不把不该看的数据放出去。</para>
/// <para>超级管理员与订阅任务（UserContext 里没有登录用户）不套用规则：
/// 前者本来就能看全部数据，后者是系统在跑、没有"当前用户"这个概念。</para>
/// </remarks>
public static class ReportScope
{
    /// <summary>列级规则：字段需要某个权限码才可见</summary>
    public sealed class ColumnRule
    {
        public string? Field { get; set; }
        public string? PermissionCode { get; set; }
    }

    /// <summary>行级规则：字段与值按运算符比较，全部命中才保留该行</summary>
    public sealed class RowRule
    {
        /// <summary>数据列字段名（或列标题）</summary>
        public string? Field { get; set; }

        /// <summary>运算符：eq / ne / contains / notcontains / in / gt / ge / lt / le / empty / notempty</summary>
        public string? Op { get; set; }

        /// <summary>值来源：const（默认，取 <see cref="Value"/>）/ userId / account / tenantId / param:参数名</summary>
        public string? Source { get; set; }

        /// <summary>常量值（Source=const 时使用）</summary>
        public string? Value { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>报表是否配置了任意权限规则</summary>
    public static bool HasScope(SysReport report)
        => !string.IsNullOrWhiteSpace(report.RowScopeDef) || !string.IsNullOrWhiteSpace(report.ColumnScopeDef);

    /// <summary>
    /// 行级规则里是否引用了「当前登录用户」才能取到的来源（<c>userId</c> / <c>account</c> /
    /// <c>tenantId</c> / <c>tenantCode</c>）
    /// </summary>
    /// <remarks>匿名分享没有登录态，这类规则在分享场景里**无法判定**：既不能按「匿名用户 id=0」去比
    /// （那会把所有行过滤掉，分享页永远空白），也不能直接跳过（那等于把「只看自己」的报表整表公开）。
    /// 所以口径是：<b>带这类规则的报表不允许生成分享链接</b>，见 <c>SysReportShareService.EnsureAsync</c>。
    /// </remarks>
    public static bool HasIdentityRowRule(SysReport report)
        => Parse<RowRule>(report.RowScopeDef).Any(rule => IsIdentitySource(rule.Source));

    /// <summary>匿名（分享链接）场景套用规则：列规则按「没有任何权限码」处理（全部隐藏），行规则只套能判定的常量/参数规则</summary>
    public static void ApplyAnonymous(
        ReportRunResult result,
        SysReport report,
        IReadOnlyDictionary<string, string?> values,
        ReportQueryContext context)
    {
        if (!result.Ok || (result.Rows.Count == 0 && result.Columns.Count == 0))
        {
            return;
        }

        ApplyColumns(result, Parse<ColumnRule>(report.ColumnScopeDef), NoPermissionCodes);
        ApplyRows(result, Parse<RowRule>(report.RowScopeDef).Where(x => !IsIdentitySource(x.Source)).ToList(), values, context);
    }

    /// <summary>匿名场景下「一个权限码都没有」的常量集合（列规则会因此隐藏对应列，fail-closed）</summary>
    private static readonly HashSet<string> NoPermissionCodes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>来源是否依赖当前登录用户</summary>
    private static bool IsIdentitySource(string? source)
    {
        var value = (source ?? "const").Trim();
        return value.Equals("userId", StringComparison.OrdinalIgnoreCase)
               || value.Equals("account", StringComparison.OrdinalIgnoreCase)
               || value.Equals("tenantId", StringComparison.OrdinalIgnoreCase)
               || value.Equals("tenantCode", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把列级与行级规则套到运行结果上（原地修改）</summary>
    public static void Apply(
        ReportRunResult result,
        SysReport report,
        bool bypass,
        IReadOnlySet<string> permissionCodes,
        IReadOnlyDictionary<string, string?> values,
        ReportQueryContext context)
    {
        if (!result.Ok || bypass || result.Rows.Count == 0 && result.Columns.Count == 0)
        {
            return;
        }

        ApplyColumns(result, Parse<ColumnRule>(report.ColumnScopeDef), permissionCodes);
        ApplyRows(result, Parse<RowRule>(report.RowScopeDef), values, context);
    }

    /// <summary>校验规则 JSON 是合法数组（保存时用）</summary>
    public static bool TryValidate(string? json, out string message)
    {
        message = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                message = "权限规则必须是 JSON 数组。";
                return false;
            }
        }
        catch (JsonException)
        {
            message = "权限规则不是合法的 JSON。";
            return false;
        }

        return true;
    }

    private static List<T> Parse<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void ApplyColumns(ReportRunResult result, List<ColumnRule> rules, IReadOnlySet<string> codes)
    {
        if (rules.Count == 0)
        {
            return;
        }

        var hidden = new HashSet<int>();
        foreach (var rule in rules)
        {
            var field = rule.Field?.Trim();
            var code = rule.PermissionCode?.Trim();
            if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(code) || codes.Contains(code))
            {
                continue;
            }

            for (var index = 0; index < result.Columns.Count; index++)
            {
                var column = result.Columns[index];
                if (string.Equals(column.Field, field, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(column.Label, field, StringComparison.OrdinalIgnoreCase))
                {
                    hidden.Add(index);
                }
            }
        }

        if (hidden.Count == 0)
        {
            return;
        }

        result.Columns = result.Columns.Where((_, index) => !hidden.Contains(index)).ToList();
        result.Rows = result.Rows
            .Select(row => row.Where((_, index) => !hidden.Contains(index)).ToList())
            .ToList();
    }

    private static void ApplyRows(
        ReportRunResult result,
        List<RowRule> rules,
        IReadOnlyDictionary<string, string?> values,
        ReportQueryContext context)
    {
        if (rules.Count == 0)
        {
            return;
        }

        var indexCache = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            var field = rule.Field?.Trim();
            if (string.IsNullOrWhiteSpace(field))
            {
                continue;
            }

            if (!indexCache.TryGetValue(field, out var index))
            {
                index = result.Columns.FindIndex(x =>
                    string.Equals(x.Field, field, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.Label, field, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    index = null;
                }

                indexCache[field] = index;
            }

            // 找不到列：fail-closed
            if (index is null or < 0)
            {
                result.Rows = [];
                return;
            }

            var expected = Resolve(rule, values, context);
            var op = (rule.Op ?? "eq").Trim().ToLowerInvariant();
            result.Rows = result.Rows
                .Where(row => Match(row[index.Value], expected, op))
                .ToList();
        }
    }

    private static string? Resolve(RowRule rule, IReadOnlyDictionary<string, string?> values, ReportQueryContext context)
    {
        var source = (rule.Source ?? "const").Trim();
        if (source.Equals("const", StringComparison.OrdinalIgnoreCase) || source.Length == 0)
        {
            return rule.Value;
        }

        if (source.Equals("userId", StringComparison.OrdinalIgnoreCase))
        {
            return context.UserId.ToString(CultureInfo.InvariantCulture);
        }

        if (source.Equals("account", StringComparison.OrdinalIgnoreCase))
        {
            return context.Account;
        }

        if (source.Equals("tenantId", StringComparison.OrdinalIgnoreCase)
            || source.Equals("tenantCode", StringComparison.OrdinalIgnoreCase))
        {
            return context.TenantId;
        }

        if (source.StartsWith("param:", StringComparison.OrdinalIgnoreCase))
        {
            var name = source[6..].Trim();
            return values.TryGetValue(name, out var value) ? value : null;
        }

        // 未知来源：返回 null，由 Match 按 fail-closed 处理
        return null;
    }

    private static bool Match(object? actual, string? expected, string op)
    {
        // 空值类规则不依赖 expected
        var text = actual is null or DBNull ? string.Empty : Convert.ToString(actual, CultureInfo.InvariantCulture) ?? string.Empty;

        switch (op)
        {
            case "empty":
                return string.IsNullOrWhiteSpace(text);
            case "notempty":
                return !string.IsNullOrWhiteSpace(text);
        }

        // 值来源解析不出来：fail-closed（行不保留）
        if (expected is null)
        {
            return false;
        }

        switch (op)
        {
            case "ne":
                return !string.Equals(text, expected, StringComparison.OrdinalIgnoreCase);
            case "contains":
                return text.Contains(expected, StringComparison.OrdinalIgnoreCase);
            case "notcontains":
                return !text.Contains(expected, StringComparison.OrdinalIgnoreCase);
            case "startswith":
                return text.StartsWith(expected, StringComparison.OrdinalIgnoreCase);
            case "endswith":
                return text.EndsWith(expected, StringComparison.OrdinalIgnoreCase);
            case "in":
            {
                var options = expected.Split([',', '，', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return options.Any(option => string.Equals(option, text, StringComparison.OrdinalIgnoreCase));
            }
            case "gt":
            case "ge":
            case "lt":
            case "le":
                return Compare(text, expected, op);
            default:
                return string.Equals(text, expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool Compare(string actual, string expected, string op)
    {
        if (decimal.TryParse(actual, NumberStyles.Any, CultureInfo.InvariantCulture, out var left)
            && decimal.TryParse(expected, NumberStyles.Any, CultureInfo.InvariantCulture, out var right))
        {
            return op switch
            {
                "gt" => left > right,
                "ge" => left >= right,
                "lt" => left < right,
                _ => left <= right
            };
        }

        if (DateTime.TryParse(actual, CultureInfo.InvariantCulture, DateTimeStyles.None, out var leftTime)
            && DateTime.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.None, out var rightTime))
        {
            return op switch
            {
                "gt" => leftTime > rightTime,
                "ge" => leftTime >= rightTime,
                "lt" => leftTime < rightTime,
                _ => leftTime <= rightTime
            };
        }

        var compared = string.Compare(actual, expected, StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            "gt" => compared > 0,
            "ge" => compared >= 0,
            "lt" => compared < 0,
            _ => compared <= 0
        };
    }
}
