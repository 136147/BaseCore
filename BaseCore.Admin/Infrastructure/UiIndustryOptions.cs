namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 公共数据三页（物料信息 / 物料属性 / 物料分类）查询行「行业」下拉的共享实现。
/// </summary>
/// <remarks>
/// 「行业」列本身是实体真实列（<c>industryCode</c>，空串 = 跨行业通用），但它在界面上是
/// 「从公共数据 · 行业包里挑一个」的关系，让人手敲一个 <c>TCM</c> 去筛，敲错一个字母就查不到任何数据、
/// 还没有任何提示。所以这一列统一：<b>下拉候选来自行业表，筛选按编码等值</b>。
/// <para>
/// 约定（与 <see cref="UiTenantOptions"/> 是同一套路）：
/// – 列名固定 <c>industryCode</c>，列规格写成 <c>industryCode|行业|select</c>，查询行才会渲染成下拉；
/// – 候选走 <c>FilterOptionSources["industryCode"]</c>，来源是 <see cref="LoadAsync"/>；
/// – 列规格必须**静态**写 select，不能等候选拉到之后再把列类型从 text 换成 select：
///   <c>EntityCrud</c> 只在首帧 <c>BuildFields()</c>（EntityCrud.State.cs:571 的 <c>_initialized</c> 守卫），
///   之后的 Fields 变更不会重建字段，换了也只是一个带输入框的空下拉；
/// – 拉不到候选（没权限 / 行业表还没建）时下拉只剩「全部」，其它列照常可用。
/// </para>
/// </remarks>
public static class UiIndustryOptions
{
    /// <summary>行业列名：必须是实体真实列，网格的查询行才认它（派生列会被服务端拒掉）。</summary>
    public const string Column = "industryCode";

    /// <summary>候选来源：公共数据 · 行业包的分页接口（与页面同一份主数据）。</summary>
    public const string Endpoint = "/api/PlatMaterialIndustry/List";

    /// <summary>
    /// 拉行业候选。行业主数据量很小（一行一个行业包），一次取 200 条足够；
    /// 接口失败时返回 <see cref="IndustryOptions.Empty"/>，只影响这一列的下拉，不影响其它筛选。
    /// </summary>
    public static async Task<IndustryOptions> LoadAsync(UiApiClient api)
    {
        var body = new Dictionary<string, object?>
        {
            ["pageIndex"] = 1,
            ["pageSize"] = 200,
            ["all"] = true,
            ["queryParams"] = new Dictionary<string, object?> { ["filedParams"] = new List<object>() }
        };

        var result = await api.PostAsync<UiPagedResult<Dictionary<string, JsonElement>>>(Endpoint, body);
        if (!result.Succeeded || result.Data?.Datas is not { Count: > 0 })
        {
            return IndustryOptions.Empty;
        }

        var items = result.Data.Datas
            .Select(item => new IndustryOption(
                Code: ReadText(item, "code")?.Trim().ToUpperInvariant() ?? string.Empty,
                Name: ReadText(item, "name")?.Trim() ?? string.Empty,
                OrderNo: ReadOrderNo(item),
                Enabled: ReadBool(item, "isEnabled")))
            .Where(x => !string.IsNullOrWhiteSpace(x.Code))
            .GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            // 行业本身的排序号优先（中医药这类自定义行业排在最后），同序号按编码，保证下拉顺序稳定
            .OrderBy(x => x.OrderNo)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToList();

        if (items.Count == 0)
        {
            return IndustryOptions.Empty;
        }

        // 下拉里显示「名称（编码）」：名称便于人读，编码是真正提交给接口做等值筛选的值；
        // 停用的行业照样列出（历史数据还挂在它上面，筛不出来的话用户会以为数据丢了），加后缀区分。
        var choices = items
            .Select(x => new KeyValuePair<string, string>(
                x.Code,
                string.IsNullOrWhiteSpace(x.Name)
                    ? x.Code
                    : x.Enabled ? $"{x.Name}（{x.Code}）" : $"{x.Name}（{x.Code}，已停用）"))
            .ToList();

        return new IndustryOptions(
            new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase)
            {
                [Column] = choices
            },
            items.ToDictionary(
                x => x.Code,
                x => string.IsNullOrWhiteSpace(x.Name) ? x.Code : x.Name,
                StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 列表单元格里的行业文案：显示行业名称，而不是那串 <c>TCM</c> 编码。
    /// </summary>
    /// <param name="options">页面上一次拉到的候选（为空也能用：退回直接显示编码）</param>
    /// <param name="code">行里的 <c>industryCode</c> 原始值</param>
    /// <param name="emptyLabel">编码为空时的文案（物料信息是「通用」，分类是「通用」）</param>
    public static string LabelOf(IndustryOptions? options, string? code, string emptyLabel)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return emptyLabel;
        }

        var key = code.Trim().ToUpperInvariant();
        if (options is not null && options.Names.TryGetValue(key, out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return key;
    }

    private static string? ReadText(Dictionary<string, JsonElement> row, string name)
        => row.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ReadBool(Dictionary<string, JsonElement> row, string name)
        => row.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static decimal ReadOrderNo(Dictionary<string, JsonElement> row)
    {
        if (!row.TryGetValue("orderNo", out var value))
        {
            return 0m;
        }

        var raw = UiFieldCatalog.RawOf(value);
        return decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number
            : 0m;
    }

    /// <summary>行业包的一行（只取下拉要用的字段）</summary>
    private sealed record IndustryOption(string Code, string Name, decimal OrderNo, bool Enabled);
}

/// <summary>行业下拉候选（公共数据三页共享）</summary>
public sealed class IndustryOptions
{
    /// <summary>接口失败 / 行业表还没建时的空实例：查询行下拉只剩「全部」</summary>
    public static IndustryOptions Empty { get; } = new(new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>(), new Dictionary<string, string>());

    public IndustryOptions(
        IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> filters,
        IReadOnlyDictionary<string, string> names)
    {
        Filters = filters;
        Names = names;
    }

    /// <summary>编码 → 行业名称（列表单元格用，见 <see cref="UiIndustryOptions.LabelOf"/>）</summary>
    public IReadOnlyDictionary<string, string> Names { get; }

    /// <summary>查询行下拉候选，结构与 EntityCrud 的 <c>FilterOptionSources</c> 一致（键 = 行业列名）</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> Filters { get; }
}
