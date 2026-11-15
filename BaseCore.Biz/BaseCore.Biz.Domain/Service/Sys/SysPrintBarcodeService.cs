using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Furion.FriendlyException;
using ZXing;
using ZXing.Common;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 打印模板里的二维码 / 条形码渲染服务
    /// </summary>
    /// <remarks>
    /// 为什么自己渲染 SVG、而不是让浏览器/前端库生成：
    /// <list type="bullet">
    /// <item>模板是「打出来」的，必须矢量：位图在 600dpi 打印机上会糊成一片；</item>
    /// <item>不引 SkiaSharp / System.Drawing：前者要带原生库，后者在 Linux 容器里要额外装 libgdiplus；</item>
    /// <item>服务端统一出图，同一份 .rtpf 在网页预览、浏览器打印、以后接服务端打印时长得一模一样。</item>
    /// </list>
    /// ZXing.Net 只负责把内容排成「码元矩阵」（<see cref="BitMatrix"/>），矩阵到 SVG 的转换在本类里做。
    /// </remarks>
    public interface ISysPrintBarcodeService
    {
        /// <summary>渲染成 SVG 字符串</summary>
        string RenderSvg(PrintBarcodeRenderRequest request);
    }

    /// <inheritdoc />
    public class SysPrintBarcodeService : ISysPrintBarcodeService, ITransient
    {
        /// <summary>支持的码制（模板里存的就是这些键名，大小写不敏感）</summary>
        private static readonly Dictionary<string, BarcodeFormat> Formats = new(StringComparer.OrdinalIgnoreCase)
        {
            ["qr"] = BarcodeFormat.QR_CODE,
            // ZXing.Net 0.16.11 的 BarcodeFormat 里没有 Micro QR（更早的 ZXing 也没稳定支持），
            // 不放进清单：列出来点了会抛「不支持」的错，比不给这个选项更糟。
            ["datamatrix"] = BarcodeFormat.DATA_MATRIX,
            ["aztec"] = BarcodeFormat.AZTEC,
            ["pdf417"] = BarcodeFormat.PDF_417,
            ["code128"] = BarcodeFormat.CODE_128,
            ["code39"] = BarcodeFormat.CODE_39,
            ["code93"] = BarcodeFormat.CODE_93,
            ["ean13"] = BarcodeFormat.EAN_13,
            ["ean8"] = BarcodeFormat.EAN_8,
            ["upca"] = BarcodeFormat.UPC_A,
            ["itf"] = BarcodeFormat.ITF,
            ["codabar"] = BarcodeFormat.CODABAR
        };

        /// <summary>一维码（条形码）——决定画布高度与是否纵向拉伸</summary>
        private static readonly HashSet<BarcodeFormat> OneDimension = new()
        {
            BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93,
            BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A,
            BarcodeFormat.ITF, BarcodeFormat.CODABAR
        };

        /// <summary>码制清单（给设计器下拉用）</summary>
        public static IEnumerable<string> SupportedKinds => Formats.Keys;

        /// <inheritdoc />
        public string RenderSvg(PrintBarcodeRenderRequest request)
        {
            if (request is null)
            {
                throw Oops.Oh("缺少条码参数。");
            }

            var content = request.Content ?? string.Empty;
            if (string.IsNullOrEmpty(content))
            {
                throw Oops.Oh("条码内容为空：模板里的条码要用 {参数名} 或固定文本给出内容。");
            }

            if (!Formats.TryGetValue((request.Kind ?? "qr").Trim(), out var format))
            {
                throw Oops.Oh($"不支持的条码类型：{request.Kind}。可用：{string.Join("、", Formats.Keys)}。");
            }

            content = NormalizeContent(format, content);

            var scale = request.Scale <= 0 ? 4 : Math.Min(request.Scale, 32);
            var barHeight = request.Height <= 0 ? 80 : Math.Min(request.Height, 600);
            var margin = Math.Max(request.Margin, 0);
            var dark = NormalizeColor(request.Foreground, "#000000");
            var light = NormalizeColor(request.Background, "#ffffff");

            var hints = new Dictionary<EncodeHintType, object>
            {
                // 中文/生僻字符走 UTF-8；ECI 让扫码器知道用的是这套编码
                { EncodeHintType.CHARACTER_SET, "UTF-8" },
                { EncodeHintType.MARGIN, margin }
            };

            BitMatrix matrix;
            try
            {
                // 宽高给 0 = 让 ZXing 按「最小可用尺寸」出矩阵，缩放交给 SVG 的 width/height
                matrix = new MultiFormatWriter().encode(content, format, 0, 0, hints);
            }
            catch (Exception ex)
            {
                throw Oops.Oh($"条码生成失败：{ex.Message}");
            }

            if (matrix is null || matrix.Width <= 0 || matrix.Height <= 0)
            {
                throw Oops.Oh($"条码生成失败：内容「{Truncate(content, 40)}」不符合 {format} 的编码规则。");
            }

            return BuildSvg(matrix, OneDimension.Contains(format), scale, barHeight, dark, light);
        }

        /// <summary>统一内容格式：EAN 只收数字，避免生成出来的条码扫不出来</summary>
        private static string NormalizeContent(BarcodeFormat format, string content)
        {
            var text = format switch
            {
                BarcodeFormat.EAN_13 or BarcodeFormat.EAN_8 or BarcodeFormat.ITF => content.Trim(),
                _ => content
            };

            if (format is BarcodeFormat.EAN_13 or BarcodeFormat.EAN_8 or BarcodeFormat.ITF)
            {
                foreach (var ch in text)
                {
                    if (!char.IsAsciiDigit(ch))
                    {
                        throw Oops.Oh($"{format} 只能是数字，当前内容：{Truncate(text, 40)}。");
                    }
                }
            }

            return text;
        }

        /// <summary>矩阵 → SVG：按行扫描连续黑块，颜色块写成 path（比逐个 rect 小一个数量级）</summary>
        private static string BuildSvg(BitMatrix matrix, bool isOneDimension, int scale, int barHeight,
            string dark, string light)
        {
            var width = matrix.Width;
            var height = matrix.Height;

            var pixelWidth = width * scale;
            // 一维码：矩阵通常只有 1 行，高度必须由外部指定，否则条码会变成一条细线
            var pixelHeight = isOneDimension ? barHeight : height * scale;

            var path = new StringBuilder();
            for (var y = 0; y < height; y++)
            {
                var x = 0;
                while (x < width)
                {
                    if (!matrix[x, y])
                    {
                        x++;
                        continue;
                    }

                    var runStart = x;
                    while (x < width && matrix[x, y])
                    {
                        x++;
                    }

                    path.Append('M').Append(runStart).Append(' ').Append(y)
                        .Append('h').Append(x - runStart).Append("v1h-").Append(x - runStart).Append('z');
                }
            }

            var svg = new StringBuilder();
            svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" ")
                .Append("width=\"").Append(pixelWidth).Append("\" height=\"").Append(pixelHeight).Append("\" ")
                .Append("viewBox=\"0 0 ").Append(width).Append(' ').Append(height).Append("\" ")
                // 一维码纵向拉伸时保持「条是条、缝是缝」，不要让浏览器插值糊掉边缘
                .Append("preserveAspectRatio=\"").Append(isOneDimension ? "none" : "xMidYMid meet").Append("\" ")
                .Append("shape-rendering=\"crispEdges\">")
                .Append("<rect x=\"0\" y=\"0\" width=\"").Append(width).Append("\" height=\"").Append(height)
                .Append("\" fill=\"").Append(light).Append("\"/>")
                .Append("<path fill=\"").Append(dark).Append("\" d=\"").Append(path)
                .Append("\"/></svg>");

            return svg.ToString();
        }

        /// <summary>颜色只收 #rgb / #rrggbb / 英文色名，防止把用户输入直接拼进 SVG 属性</summary>
        private static string NormalizeColor(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            var text = value.Trim();
            var ok = text.Length is 4 or 7 && text[0] == '#'
                     || text.All(ch => char.IsAsciiLetter(ch));

            return ok ? text : fallback;
        }

        private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
    }
}
