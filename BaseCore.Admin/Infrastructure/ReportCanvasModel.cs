using System.Text.Json;
using System.Text.Json.Serialization;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 报表画布 JSON 模型（自由布局）。同一份 JSON 既用于设计器，也用于运行页/打印渲染：
/// <c>{ "canvas": { "width": 1000, "height": 600, "unit": "px", "grid": 8 },
///     "components": [ { "id": "c1", "type": "table", "x": 24, "y": 24, "w": 480, "h": 240, "z": 1, "props": { ... } } ] }</c>
/// 字段全部小驼峰；无法识别的字段忽略，解析失败退回空白画布。
/// </summary>
public sealed class ReportCanvasSpec
{
    public ReportCanvasSize Canvas { get; set; } = new();

    public List<ReportCanvasItem> Components { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>组件类型：text / table / chart / param / image / line / pagebreak</summary>
    public static readonly string[] Types =
        ["text", "table", "chart", "param", "image", "line", "pagebreak"];

    public static string TypeName(string? type) => (type ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "text" => "文本",
        "table" => "表格",
        "chart" => "图表",
        "param" => "参数",
        "image" => "图片",
        "line" => "分割线",
        "pagebreak" => "分页",
        _ => type ?? "组件"
    };

    /// <summary>默认尺寸（按类型）</summary>
    public static (int W, int H) DefaultSize(string type) => type switch
    {
        "table" => (560, 260),
        "chart" => (520, 300),
        "text" => (240, 48),
        "param" => (200, 48),
        "image" => (240, 160),
        "line" => (480, 12),
        "pagebreak" => (480, 24),
        _ => (200, 60)
    };

    public static ReportCanvasSpec Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ReportCanvasSpec();
        }

        try
        {
            var spec = JsonSerializer.Deserialize<ReportCanvasSpec>(json, JsonOptions);
            return spec ?? new ReportCanvasSpec();
        }
        catch (JsonException)
        {
            return new ReportCanvasSpec();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>新增组件（自动分配 id 与层级）</summary>
    public ReportCanvasItem Add(string type, int? x = null, int? y = null)
    {
        var (w, h) = DefaultSize(type);
        var item = new ReportCanvasItem
        {
            Id = "c" + Guid.NewGuid().ToString("N")[..8],
            Type = type,
            X = x ?? 48,
            Y = y ?? 48,
            W = w,
            H = h,
            Z = Components.Count == 0 ? 1 : Components.Max(v => v.Z) + 1,
            Props = new ReportCanvasProps
            {
                FontSize = 14,
                Align = "left",
                ChartType = "bar"
            }
        };
        Components.Add(item);
        return item;
    }

    public ReportCanvasItem? Find(string? id)
        => string.IsNullOrWhiteSpace(id) ? null : Components.FirstOrDefault(v => v.Id == id);

    public void Remove(string? id)
    {
        var item = Find(id);
        if (item is not null)
        {
            Components.Remove(item);
        }
    }

    public void Move(string? id, int direction)
    {
        var item = Find(id);
        if (item is null)
        {
            return;
        }

        var others = Components.Where(v => v.Id != item.Id).ToList();
        item.Z = direction > 0
            ? (others.Count == 0 ? 1 : others.Max(v => v.Z) + 1)
            : (others.Count == 0 ? 1 : others.Min(v => v.Z) - 1);
    }
}

/// <summary>画布尺寸与栅格</summary>
public sealed class ReportCanvasSize
{
    public int Width { get; set; } = 1000;

    public int Height { get; set; } = 600;

    public string Unit { get; set; } = "px";

    public int Grid { get; set; } = 8;
}

/// <summary>画布上的一个组件</summary>
public sealed class ReportCanvasItem
{
    public string Id { get; set; } = string.Empty;

    public string Type { get; set; } = "text";

    public int X { get; set; }

    public int Y { get; set; }

    public int W { get; set; } = 200;

    public int H { get; set; } = 60;

    public int Z { get; set; }

    public ReportCanvasProps Props { get; set; } = new();
}

/// <summary>画布拖动开始事件（move=移动组件，resize=拉伸右下角）</summary>
public sealed class ReportCanvasDragStart
{
    public string Id { get; set; } = string.Empty;

    public string Mode { get; set; } = "move";

    public double ClientX { get; set; }

    public double ClientY { get; set; }
}

/// <summary>画布拖动过程事件</summary>
public sealed class ReportCanvasDragArgs
{
    public double ClientX { get; set; }

    public double ClientY { get; set; }
}

/// <summary>组件属性（按类型取用，未用到的字段为 null 时不落 JSON）</summary>
public sealed class ReportCanvasProps
{
    /// <summary>文本内容；param 类型时写参数名</summary>
    public string? Text { get; set; }

    /// <summary>image 类型的图片地址</summary>
    public string? Url { get; set; }

    /// <summary>chart 类型：bar / line / pie</summary>
    public string? ChartType { get; set; }

    public string? Title { get; set; }

    /// <summary>chart 类型的分类列（为空时取第一列）</summary>
    public string? LabelField { get; set; }

    /// <summary>chart 类型的数值列（为空时取第一个数值列）</summary>
    public string? ValueField { get; set; }

    /// <summary>table / chart 绑定的数据集编码（为空表示跟报表走，用报表自己的数据集）</summary>
    public string? DatasetCode { get; set; }

    public int FontSize { get; set; } = 14;

    /// <summary>left / center / right</summary>
    public string? Align { get; set; }

    public bool Bold { get; set; }

    public string? Color { get; set; }
}

/// <summary>
/// 报表整页背景（看板与表格报表共用一份）：存在 <c>SysReport.BackgroundDef</c>，
/// JSON 形如 <c>{ "mode": "default|image|none", "url": "/api/file/stream?fileKey=…", "fileId": 123, "fit": "cover|contain|repeat" }</c>。
/// 白名单与报表服务端的 <c>SysReportService.TryNormalizeBackground</c> 一致；解析失败一律退回默认背景。
/// </summary>
public sealed class ReportBackgroundSpec
{
    public const string ModeDefault = "default";
    public const string ModeImage = "image";
    public const string ModeNone = "none";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>default（浅色渐变 + 细网格）/ image / none</summary>
    public string Mode { get; set; } = ModeDefault;

    public string? Url { get; set; }

    public decimal? FileId { get; set; }

    /// <summary>cover / contain / repeat</summary>
    public string Fit { get; set; } = "cover";

    public bool IsNone => string.Equals(Mode, ModeNone, StringComparison.OrdinalIgnoreCase);

    public bool IsImage => string.Equals(Mode, ModeImage, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(Url);

    /// <summary>既不是图片也不是「无背景」→ 用样式表里的默认浅色网格</summary>
    public bool IsDefault => !IsNone && !IsImage;

    /// <summary>给容器加的类名：is-default / is-image / is-none（配合 .bc-report-bg）</summary>
    public string CssClass => IsNone ? "is-none" : (IsImage ? "is-image" : "is-default");

    /// <summary>
    /// 给 <c>.bc-canvas</c> 加的类名。默认背景要用 <c>is-default-bg</c> 才会多画一层浅色渐变
    /// （<c>.bc-canvas</c> 自带的白底 + 网格只够当"细网格"用）；图片由内联样式覆盖，不加类。
    /// </summary>
    public string CanvasClass => IsNone ? "is-none-bg" : (IsImage ? string.Empty : "is-default-bg");

    public static ReportBackgroundSpec Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ReportBackgroundSpec();
        }

        try
        {
            var spec = JsonSerializer.Deserialize<ReportBackgroundSpec>(json, JsonOptions) ?? new ReportBackgroundSpec();
            var mode = (spec.Mode ?? string.Empty).Trim().ToLowerInvariant();
            spec.Mode = mode is ModeImage or ModeNone ? mode : ModeDefault;
            var fit = (spec.Fit ?? string.Empty).Trim().ToLowerInvariant();
            spec.Fit = fit is "contain" or "repeat" ? fit : "cover";
            if (spec.Mode == ModeImage && string.IsNullOrWhiteSpace(spec.Url))
            {
                spec.Mode = ModeDefault;
            }

            return spec;
        }
        catch (JsonException)
        {
            return new ReportBackgroundSpec();
        }
    }

    /// <summary>
    /// 容器内联样式。默认背景返回空串（浅色网格由 <c>.bc-canvas</c> / <c>.bc-report-bg</c> 的样式表给），
    /// 图片与「无背景」才需要覆盖。
    /// </summary>
    public string Css()
    {
        if (IsNone)
        {
            return "background-image:none;background-color:transparent;";
        }

        if (!IsImage)
        {
            return string.Empty;
        }

        var url = $"url('{EscapeUrl(Url!)}')";
        return Fit == "repeat"
            ? $"background-image:{url};background-repeat:repeat;background-size:auto;"
            : $"background-image:{url};background-repeat:no-repeat;background-position:center center;background-size:{(Fit == "contain" ? "contain" : "cover")};";
    }

    private static string EscapeUrl(string url)
        => url.Replace("\\", "\\\\").Replace("'", "\\'");
}
