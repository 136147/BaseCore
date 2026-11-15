using BaseCore.DBCore.ViewModel;
using BaseCore.Files.Domain;
using Furion.DynamicApiController;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Mvc;
using System.Text;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// CPCL 指令测试（蓝牙标签机）
    /// </summary>
    /// <remarks>
    /// <para>
    /// CPCL 指令由打印服务的浏览器脚本 <c>BaseCore.PrintHost/wwwroot/cpcl.js</c> 生成（文字/表格/条码都要先
    /// 栅格化成十六进制位图，只能在浏览器里用 canvas 做），所以这里不是「指令生成接口」，而是
    /// <b>指令留档接口</b>：打印服务把生成好的指令 POST 过来，服务端落一份 <c>.txt</c> 到文件管理
    /// （<c>bizType = print-cpcl</c>、公开可访问），用户在「文件管理」里就能直接打开看指令是否正确。
    /// </para>
    /// <para>
    /// 权限码 <c>ui_print_cpcl:test</c> 在 <c>JwtHandler.CustomActionPermissions</c> 里登记为
    /// <c>sys_print_template:list</c>（能看模板列表的人就能做指令自测）。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "CPCL 指令测试", Description = "把浏览器生成的 CPCL 指令留档到文件管理")]
    public class UiPrintCpclController(IFileService fileService) : IDynamicApiController
    {
        /// <summary>CPCL 指令留档：上传成文件管理里的一份 .txt，返回访问地址</summary>
        [HttpPost]
        public async Task<PrintCpclTestResult> Test(PrintCpclTestRequest data)
        {
            var content = (data.Content ?? string.Empty).Replace("\0", string.Empty);
            if (string.IsNullOrWhiteSpace(content))
            {
                throw Oops.Oh("CPCL 指令内容为空，无法留档。");
            }

            // 这里只收「打印接口返回的 CPCL 指令」：模板正文是 .rtpf 的 JSON，传进来只会误导排查。
            // 指令是纯文本行（TEXT / BARCODE / EG / FORM / PRINT …），以 { 或 [ 开头的肯定是模板 JSON。
            var trimmed = content.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                throw Oops.Oh("上传内容是模板 JSON，不是 CPCL 指令。请从打印服务的「CPCL 自测 / 留档 CPCL」生成指令后再上传。");
            }

            if (!content.Contains("FORM", StringComparison.OrdinalIgnoreCase)
                && !content.Contains("PRINT", StringComparison.OrdinalIgnoreCase)
                && !content.Contains("TEXT", StringComparison.OrdinalIgnoreCase)
                && !content.Contains("BARCODE", StringComparison.OrdinalIgnoreCase)
                && !content.Contains("EG ", StringComparison.OrdinalIgnoreCase))
            {
                throw Oops.Oh("内容里没有 CPCL 指令（TEXT / BARCODE / EG / FORM / PRINT），无法留档。");
            }

            var code = NormalizeCode(data.Code);
            var fileName = $"{code}-cpcl-{DateTime.Now:yyyyMMddHHmmss}.txt";

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
            var file = await fileService.UploadAsync(
                stream,
                fileName,
                "text/plain; charset=utf-8",
                "print-cpcl",
                code,
                // 公开：指令本身不含业务数据（参数值已按本次填写渲染），要让用户点开链接就能看，
                // 否则「文件管理」里下载还要再走一次登录态与权限判断。
                isPublic: true);

            var url = file.Url;
            if (string.IsNullOrWhiteSpace(url) && file.Id > 0)
            {
                url = await fileService.GetUrlAsync(file.Id);
            }

            return new PrintCpclTestResult
            {
                FileId = file.Id,
                FileKey = file.FileKey,
                FileName = fileName,
                Url = url,
                Size = Encoding.UTF8.GetByteCount(content)
            };
        }

        /// <summary>模板编码做文件前缀：只留字母数字与 -_，避免非法文件名</summary>
        private static string NormalizeCode(string? code)
        {
            var raw = (code ?? string.Empty).Trim();
            if (raw.Length == 0)
            {
                return "cpcl";
            }

            var builder = new StringBuilder(raw.Length);
            foreach (var ch in raw)
            {
                builder.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
            }

            var normalized = builder.ToString().Trim('_');
            if (normalized.Length == 0)
            {
                return "cpcl";
            }

            return normalized.Length > 40 ? normalized[..40] : normalized;
        }
    }
}
