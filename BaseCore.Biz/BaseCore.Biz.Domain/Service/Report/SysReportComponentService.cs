using System.Text.Json;
using System.Text.Json.Nodes;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表组件（组件库）：看板设计器左侧「我的组件」的数据来源。
/// </summary>
/// <remarks>
/// 组件只存模板（类型 + Props JSON + 默认宽高），画布上的位置属于具体报表的 CanvasDef。
/// 这样「组件管理」页调好的文本/图表样式，能在任意看板里拖进来复用；
/// 组件被删除也不影响已经画在画布上的报表（画布存的是展开后的组件快照）。
/// </remarks>
public class SysReportComponentService
    : BaseServiceT<SysReportComponent, SysReportComponentSaveDto, SysReportComponentOutDto, SysReportComponentSearchDto>,
        ISysReportComponentService
{
    /// <summary>编码/名称上限，与 BaseCode 的列宽一致</summary>
    private const int MaxCodeLength = 20;

    /// <summary>Props 不是 JSON 时给用户的提示（JSON 由设计器生成，用户正常不会碰到）</summary>
    private const string PropsJsonError = "组件属性必须是合法的 JSON 对象（设计器里「保存为组件」会自动生成）。";

    /// <summary>组件类型上限（0 文本 / 1 表格 / 2 图表 / 3 参数 / 4 图片 / 5 分隔线 / 6 组合）</summary>
    private const int MaxComponentType = 6;

    /// <summary>组合组件（多选多个基础控件一起保存）的类型号</summary>
    private const int ComboComponentType = 6;

    /// <summary>一个组合里最多允许的控件个数</summary>
    private const int MaxComboItems = 50;

    /// <summary>组合里单个控件的最小宽高（与设计器 MIN_W / MIN_H 对齐）</summary>
    private const int MinComboItemWidth = 24;

    private const int MinComboItemHeight = 12;

    /// <summary>组合/组件坐标与尺寸上限</summary>
    private const int MaxComboExtent = 4000;

    /// <summary>主数据不做组织数据范围过滤</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 新增前：规范化 + 同租户编码查重
    /// </summary>
    protected override async Task<(bool, string)> AddCheckBefore(SysReportComponentSaveDto data)
    {
        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var alive = await Db.Queryable<SysReportComponent>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == data.Code)
            .AnyAsync();
        if (alive)
        {
            return (false, $"组件编码 {data.Code} 已存在！");
        }

        // 软删的行仍占着 (code, tenantid) 唯一索引，直接 INSERT 会撞 23505（界面只看到 500）。
        // 「删掉组件、之后又用同一个编码存一次」是很自然的操作（组件库里删完再从画布保存），
        // 所以照数据集服务的口径把旧行原地复活，而不是让用户换个编码。
        // 注意必须 IgnoreAllFilters：全局软删过滤器会把 isdeleted = false 追加进 WHERE，
        // 直接查 x.IsDeleted 永远查不到行（这里曾经因此白写了复活分支，仍然 500）。
        var ctxTenantId = string.IsNullOrWhiteSpace(HttpContextHelper.DataTenantId)
            ? HttpContextHelper.TenantId
            : HttpContextHelper.DataTenantId;
        var removed = await Db.Queryable<SysReportComponent>()
            .IgnoreAllFilters()
            .Where(x => x.Code == data.Code && x.IsDeleted && x.TenantId == ctxTenantId)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            removed.Name = data.Name;
            removed.ComponentType = data.ComponentType;
            removed.Props = data.Props;
            removed.Width = data.Width;
            removed.Height = data.Height;
            removed.SortNo = data.SortNo;
            removed.Remark = data.Remark;
            removed.IsEnabled = data.IsEnabled;
            removed.IsDeleted = false;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"组件编码 {data.Code} 曾被删除（仍占用唯一索引），已按这次提交的内容恢复该记录，刷新列表即可看到。");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// 修改前：规范化 + 编码查重（排除自己）
    /// </summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysReportComponentSaveDto data)
    {
        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var alive = await Db.Queryable<SysReportComponent>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Code == data.Code && x.Id != data.Id)
            .AnyAsync();
        if (alive)
        {
            return (false, $"组件编码 {data.Code} 已存在！");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// 规范化：编码/名称必填且不超长，类型在范围内，Props 为空或合法 JSON，宽高超界时夹紧。
    /// </summary>
    private static string Normalize(SysReportComponentSaveDto data)
    {
        data.Code = data.Code?.Trim();
        data.Name = data.Name?.Trim();
        data.Remark = string.IsNullOrWhiteSpace(data.Remark) ? null : data.Remark!.Trim();

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "组件编码不能为空。";
        }

        if (data.Code.Length > MaxCodeLength)
        {
            return $"组件编码不能超过 {MaxCodeLength} 个字符。";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "组件名称不能为空。";
        }

        if (data.Name.Length > MaxCodeLength)
        {
            return $"组件名称不能超过 {MaxCodeLength} 个字符。";
        }

        if (data.ComponentType is < 0 or > MaxComponentType)
        {
            return "组件类型不合法。";
        }

        if (data.Width is > 0)
        {
            data.Width = Math.Clamp(data.Width.Value, 24, 4000);
        }
        else
        {
            data.Width = null;
        }

        if (data.Height is > 0)
        {
            data.Height = Math.Clamp(data.Height.Value, 16, 4000);
        }
        else
        {
            data.Height = null;
        }

        if (string.IsNullOrWhiteSpace(data.Props))
        {
            data.Props = "{}";
            return data.ComponentType == ComboComponentType
                ? "组合组件至少要包含一个控件（设计器里多选后点「保存为组合」会自动生成）。"
                : string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(data.Props);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return PropsJsonError;
            }

            // 存回规范化后的紧凑 JSON（设计器回传带缩进，库里没必要留那么多空白）
            data.Props = document.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return PropsJsonError;
        }

        if (data.ComponentType == ComboComponentType)
        {
            return NormalizeCombo(data);
        }

        return string.Empty;
    }

    /// <summary>
    /// 组合组件（ComponentType = 6）的 Props 校验：<c>{ "items": [{ type, x, y, w, h, props }] }</c>
    /// </summary>
    /// <remarks>
    /// 组合只存「相对组合原点的子控件快照」，放到看板时由设计器展开成普通组件，
    /// 所以这里要守住结构：子控件只能是基础类型（0–5，不能再套组合）、个数有上限，
    /// 宽高按子控件的包围盒重算（前端传什么都不作为权威值）。
    /// </remarks>
    private static string NormalizeCombo(SysReportComponentSaveDto data)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(data.Props!);
        }
        catch (JsonException)
        {
            return PropsJsonError;
        }

        if (node is not JsonObject root)
        {
            return PropsJsonError;
        }

        if (root["items"] is not JsonArray items || items.Count == 0)
        {
            return "组合组件缺少 items 数组（设计器里多选后点「保存为组合」会自动生成）。";
        }

        if (items.Count > MaxComboItems)
        {
            return $"一个组合最多 {MaxComboItems} 个控件。";
        }

        var normalized = new JsonArray();
        var maxRight = 0;
        var maxBottom = 0;

        for (var index = 0; index < items.Count; index++)
        {
            if (items[index] is not JsonObject item)
            {
                return $"组合里第 {index + 1} 个控件不是合法的 JSON 对象。";
            }

            var type = ReadInt(item, "type", -1);
            if (type is < 0 or >= ComboComponentType)
            {
                return $"组合里第 {index + 1} 个控件的类型不合法（只能是文本/表格/图表/参数/图片/分隔线）。";
            }

            var x = Math.Clamp(ReadInt(item, "x", 0), 0, MaxComboExtent);
            var y = Math.Clamp(ReadInt(item, "y", 0), 0, MaxComboExtent);
            var w = Math.Clamp(ReadInt(item, "w", MinComboItemWidth), MinComboItemWidth, MaxComboExtent);
            var h = Math.Clamp(ReadInt(item, "h", MinComboItemHeight), MinComboItemHeight, MaxComboExtent);

            if (item["props"] is not null and not JsonObject)
            {
                return $"组合里第 {index + 1} 个控件的属性必须是 JSON 对象。";
            }

            var itemProps = item["props"] as JsonObject ?? new JsonObject();
            normalized.Add(new JsonObject
            {
                ["type"] = type,
                ["x"] = x,
                ["y"] = y,
                ["w"] = w,
                ["h"] = h,
                ["props"] = itemProps.DeepClone()
            });

            maxRight = Math.Max(maxRight, x + w);
            maxBottom = Math.Max(maxBottom, y + h);
        }

        root["items"] = normalized;
        data.Props = root.ToJsonString();

        // 组合自身的默认尺寸 = 子控件包围盒（放到画布时也按这个比例缩放/居中）
        data.Width = Math.Clamp(maxRight, MinComboItemWidth, MaxComboExtent);
        data.Height = Math.Clamp(maxBottom, 16, MaxComboExtent);
        return string.Empty;
    }

    /// <summary>
    /// 容错读取 JSON 里的整数（number / 数字字符串都能用），缺省或非法时给 fallback
    /// </summary>
    private static int ReadInt(JsonObject node, string name, int fallback)
    {
        if (node[name] is not JsonValue value)
        {
            return fallback;
        }

        if (value.TryGetValue<int>(out var intValue))
        {
            return intValue;
        }

        if (value.TryGetValue<double>(out var doubleValue))
        {
            return (int)Math.Round(doubleValue);
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : fallback;
    }
}

/// <summary>
/// 报表组件服务契约（组件库增删改查）
/// </summary>
public interface ISysReportComponentService
    : IBaseServiceT<SysReportComponent, SysReportComponentSaveDto, SysReportComponentOutDto, SysReportComponentSearchDto>
{
}
