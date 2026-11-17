using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace BaseCore.Biz.Application.Report;

/// <summary>
/// 报表 PDF 导出（纯托管实现，不依赖 Chromium / wkhtmltopdf）。
/// </summary>
/// <remarks>
/// <para>
/// 中文字体是这套实现唯一的系统依赖：PDF 必须嵌入字形，而 PdfSharp 不会自动找系统字体。
/// 这里按顺序尝试 <c>Report:PdfFontPath</c> 配置、Windows 自带的 simhei / simkai / simfang / Deng / simsunb，
/// 再退到 Linux 常见中文字体。找不到时抛出可读的中文异常，由控制器转成接口错误文案。
/// </para>
/// <para>
/// 版式刻意保持简单：标题 + 元信息 + 带表头的表格 + 页脚页码。画布/单元格报表在界面上有各自的渲染器，
/// PDF 统一输出「数据表」形态，保证任何布局都能导出一份可归档的报表。
/// </para>
/// </remarks>
public static class ReportPdfWriter
{
    private const string FaceName = "BCReport";
    private const double Margin = 36;
    private const double TableHeaderHeight = 20;
    private const double TableRowHeight = 18;

    private static readonly object FontGate = new();
    private static bool _fontReady;

    /// <summary>把执行结果写成 PDF 字节流。</summary>
    public static byte[] Build(string title, ReportRunResult result, ReportPdfOptions? options = null)
    {
        EnsureFont();
        options ??= new ReportPdfOptions();

        var columns = result.Columns is { Count: > 0 } ? result.Columns : BuildFallbackColumns(result.Rows);
        var rows = result.Rows ?? new List<List<object?>>();
        var maxRows = Math.Clamp(options.MaxRows, 1, 5000);
        var truncated = result.Truncated || rows.Count > maxRows;
        if (rows.Count > maxRows)
        {
            rows = rows.Take(maxRows).ToList();
        }

        var heading = string.IsNullOrWhiteSpace(title) ? "报表" : title.Trim();
        var meta = $"生成时间 {DateTime.Now:yyyy-MM-dd HH:mm} · 共 {Math.Max(result.Total, rows.Count):N0} 行"
                   + (truncated ? "（内容过多，PDF 仅输出前 " + maxRows + " 行）" : string.Empty);

        using var document = new PdfDocument();
        document.Info.Title = heading;

        var paper = MapPaper(options.PaperSize);
        var pages = new List<PdfPage>();
        var titleFont = new XFont(FaceName, 16, XFontStyleEx.Bold);
        var metaFont = new XFont(FaceName, 8.5);
        var headFont = new XFont(FaceName, 9, XFontStyleEx.Bold);
        var cellFont = new XFont(FaceName, 8.5);
        var borderPen = new XPen(XColors.LightGray, 0.4);
        var linePen = new XPen(XColors.LightGray, 0.5);
        var headBrush = new XSolidBrush(XColor.FromArgb(0xF1, 0xF5, 0xF9));

        PdfPage AddPage()
        {
            var page = document.AddPage();
            page.Size = paper;
            if (options.Landscape)
            {
                page.Orientation = PageOrientation.Landscape;
            }

            pages.Add(page);
            return page;
        }

        var currentPage = AddPage();
        var pageWidth = currentPage.Width.Point;
        var pageHeight = currentPage.Height.Point;
        var tableWidth = pageWidth - (Margin * 2);
        var widths = MeasureWidths(columns, rows, tableWidth);
        var bottom = pageHeight - Margin - 16;

        var gfx = XGraphics.FromPdfPage(currentPage);
        double y;
        try
        {
            y = Margin;
            gfx.DrawString(heading, titleFont, XBrushes.Black, new XRect(Margin, y, tableWidth, titleFont.Height), XStringFormats.TopLeft);
            y += titleFont.Height + 4;
            gfx.DrawString(meta, metaFont, XBrushes.DimGray, new XRect(Margin, y, tableWidth, metaFont.Height), XStringFormats.TopLeft);
            y += metaFont.Height + 10;

            DrawHeader(gfx, columns, widths, y, headFont, headBrush, borderPen);
            y += TableHeaderHeight;

            if (rows.Count == 0)
            {
                gfx.DrawString("（无数据）", cellFont, XBrushes.Gray, new XRect(Margin, y, tableWidth, TableRowHeight), XStringFormats.CenterLeft);
                y += TableRowHeight;
            }
            else
            {
                foreach (var row in rows)
                {
                    if (y + TableRowHeight > bottom)
                    {
                        gfx.Dispose();
                        currentPage = AddPage();
                        pageWidth = currentPage.Width.Point;
                        pageHeight = currentPage.Height.Point;
                        bottom = pageHeight - Margin - 16;
                        gfx = XGraphics.FromPdfPage(currentPage);
                        y = Margin;
                        DrawHeader(gfx, columns, widths, y, headFont, headBrush, borderPen);
                        y += TableHeaderHeight;
                    }

                    var x = Margin;
                    for (var c = 0; c < columns.Count; c++)
                    {
                        var width = c < widths.Length ? widths[c] : 0;
                        var text = c < row.Count ? FormatValue(row[c]) : string.Empty;
                        var rect = new XRect(x, y, width, TableRowHeight);
                        gfx.DrawRectangle(borderPen, rect);
                        var format = columns[c].IsNumeric ? XStringFormats.CenterRight : XStringFormats.CenterLeft;
                        gfx.DrawString(ClipText(gfx, text, cellFont, Math.Max(width - 8, 12)), cellFont, XBrushes.Black, rect, format);
                        x += width;
                    }

                    y += TableRowHeight;
                }
            }
        }
        finally
        {
            gfx.Dispose();
        }

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            using var footGfx = XGraphics.FromPdfPage(page);
            var lineY = page.Height.Point - Margin + 2;
            footGfx.DrawLine(linePen, Margin, lineY, page.Width.Point - Margin, lineY);
            var left = $"BaseCore 报表 · {heading}";
            var right = $"第 {i + 1} 页 / 共 {pages.Count} 页";
            var footerRect = new XRect(Margin, lineY + 3, page.Width.Point - (Margin * 2), metaFont.Height);
            footGfx.DrawString(left, metaFont, XBrushes.Gray, footerRect, XStringFormats.TopLeft);
            footGfx.DrawString(right, metaFont, XBrushes.Gray, footerRect, XStringFormats.TopRight);
        }

        using var stream = new MemoryStream();
        document.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    private static void DrawHeader(XGraphics gfx, List<ReportColumnOutDto> columns, double[] widths, double y, XFont headFont, XBrush headBrush, XPen pen)
    {
        var x = Margin;
        for (var c = 0; c < columns.Count; c++)
        {
            var width = c < widths.Length ? widths[c] : 0;
            var rect = new XRect(x, y, width, TableHeaderHeight);
            gfx.DrawRectangle(headBrush, rect);
            gfx.DrawRectangle(pen, rect);
            gfx.DrawString(ClipText(gfx, columns[c].Label ?? columns[c].Field, headFont, Math.Max(width - 8, 12)), headFont, XBrushes.Black, rect, XStringFormats.CenterLeft);
            x += width;
        }
    }

    private static double[] MeasureWidths(List<ReportColumnOutDto> columns, List<List<object?>> rows, double tableWidth)
    {
        if (columns.Count == 0)
        {
            return Array.Empty<double>();
        }

        var weights = new double[columns.Count];
        for (var c = 0; c < columns.Count; c++)
        {
            var max = (columns[c].Label ?? columns[c].Field ?? string.Empty).Length;
            foreach (var row in rows.Take(200))
            {
                if (c >= row.Count)
                {
                    continue;
                }

                var length = FormatValue(row[c]).Length;
                if (length > max)
                {
                    max = length;
                }
            }

            weights[c] = Math.Clamp(max, 6, 24);
        }

        var sum = weights.Sum();
        if (sum <= 0)
        {
            sum = columns.Count;
        }

        var widths = new double[columns.Count];
        for (var c = 0; c < columns.Count; c++)
        {
            widths[c] = tableWidth * weights[c] / sum;
        }

        return widths;
    }

    private static List<ReportColumnOutDto> BuildFallbackColumns(List<List<object?>>? rows)
    {
        var count = rows is { Count: > 0 } ? rows[0].Count : 0;
        var columns = new List<ReportColumnOutDto>(count);
        for (var i = 0; i < count; i++)
        {
            columns.Add(new ReportColumnOutDto { Field = "c" + (i + 1), Label = "列" + (i + 1) });
        }

        return columns;
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss"),
            DateOnly date => date.ToString("yyyy-MM-dd"),
            bool flag => flag ? "是" : "否",
            decimal number => number.ToString("0.####"),
            double number => number.ToString("0.####"),
            float number => number.ToString("0.####"),
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string ClipText(XGraphics gfx, string? text, XFont font, double maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
        {
            return string.Empty;
        }

        if (gfx.MeasureString(text, font).Width <= maxWidth)
        {
            return text;
        }

        var clipped = text;
        while (clipped.Length > 1 && gfx.MeasureString(clipped + "…", font).Width > maxWidth)
        {
            clipped = clipped[..^1];
        }

        return clipped + "…";
    }

    private static PageSize MapPaper(string? paperSize)
    {
        return (paperSize ?? "A4").Trim().ToUpperInvariant() switch
        {
            "A3" => PageSize.A3,
            "A5" => PageSize.A5,
            "LETTER" => PageSize.Letter,
            "LEGAL" => PageSize.Legal,
            _ => PageSize.A4
        };
    }

    /// <summary>PdfSharp 不会自动找系统字体，第一次导出时确定一份可嵌入的中文 TTF。</summary>
    private static void EnsureFont()
    {
        if (_fontReady)
        {
            return;
        }

        lock (FontGate)
        {
            if (_fontReady)
            {
                return;
            }

            var path = ResolveFontPath();
            if (path is null)
            {
                throw new InvalidOperationException(
                    "导出 PDF 需要一份中文 TTF 字体：请在 appsettings.json 配置 Report:PdfFontPath 指向字体文件（Windows 默认会尝试 simhei/simkai/simfang/Deng）。");
            }

            GlobalFontSettings.FontResolver = new SingleFontResolver(path);
            _fontReady = true;
        }
    }

    private static string? ResolveFontPath()
    {
        try
        {
            var configured = App.GetConfig<string>("Report:PdfFontPath");
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            {
                return configured;
            }
        }
        catch
        {
            // 自检/迁移这类没有宿主配置的场景：读不到配置就继续走内置候选列表。
        }

        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var candidates = new[]
        {
            Path.Combine(fonts, "simhei.ttf"),
            Path.Combine(fonts, "simkai.ttf"),
            Path.Combine(fonts, "simfang.ttf"),
            Path.Combine(fonts, "Deng.ttf"),
            Path.Combine(fonts, "simsunb.ttf"),
            "/usr/share/fonts/truetype/arphic/uming.ttf",
            "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttf"
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private sealed class SingleFontResolver : IFontResolver
    {
        private readonly string _path;
        private byte[]? _data;

        public SingleFontResolver(string path)
        {
            _path = path;
        }

        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
        {
            return new FontResolverInfo(FaceName, isBold, isItalic);
        }

        public byte[] GetFont(string faceName)
        {
            return _data ??= File.ReadAllBytes(_path);
        }
    }
}

/// <summary>PDF 导出选项。</summary>
public sealed class ReportPdfOptions
{
    /// <summary>纸张：A3 / A4 / A5 / Letter / Legal，默认 A4。</summary>
    public string? PaperSize { get; set; } = "A4";

    /// <summary>横向。</summary>
    public bool Landscape { get; set; }

    /// <summary>最多输出多少行（默认 2000）。</summary>
    public int MaxRows { get; set; } = 2000;
}
