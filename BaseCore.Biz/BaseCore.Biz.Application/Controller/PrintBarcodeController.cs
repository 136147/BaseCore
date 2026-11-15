using Furion.DynamicApiController;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Biz.Application
{
    /// <summary>
    /// 打印模板里的条码 / 二维码渲染（服务端出 SVG）
    /// </summary>
    /// <remarks>
    /// 只有一个 POST 入口：<c>POST /api/PrintBarcode/Svg</c>，请求体是 <see cref="PrintBarcodeRenderRequest"/>，
    /// 响应体直接是 SVG 文本（<c>image/svg+xml</c>）。
    /// <para>
    /// 为什么不是 GET + 查询串：本仓约定接口一律 POST、参数走请求体（SelfTest 的「所有动作都支持 POST /
    /// 参数都是请求体类」两项断言会拦 GET + 裸参数）。页面里的 <c>&lt;img src&gt;</c> 由打印宿主
    /// （BaseCore.PrintHost）用同源的 <c>/api/print/barcode</c> 代转一次，那边才是 GET。
    /// </para>
    /// 参数不落库：条码内容通常由打印参数在渲染时替换出来。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "打印条码", Description = "打印模板的二维码 / 条形码渲染")]
    public class PrintBarcodeController(ISysPrintBarcodeService ISysPrintBarcodeService) : IDynamicApiController
    {
        /// <summary>
        /// 渲染为 SVG
        /// </summary>
        /// <remarks>
        /// 返回字符串而不是 <c>ContentResult</c>：本仓统一结果包装（<c>CustomUnifyResultProvider</c>）
        /// 会把动作返回值塞进 <c>ApiRepData.data</c>，直接回二进制/文本流反而会被包上一层 JSON。
        /// 取图的调用方（打印宿主）读 <c>data.svg</c> 再自己以 <c>image/svg+xml</c> 回给浏览器。
        /// </remarks>
        [HttpPost]
        public BarcodeSvgResult Svg(PrintBarcodeRenderRequest request)
        {
            return new BarcodeSvgResult { Svg = ISysPrintBarcodeService.RenderSvg(request) };
        }
    }

    /// <summary>
    /// 条码渲染结果
    /// </summary>
    public class BarcodeSvgResult
    {
        /// <summary>SVG 文本</summary>
        public string Svg { get; set; } = string.Empty;
    }
}
