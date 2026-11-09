namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 一次“带令牌下载”的结果（导出 Excel、下载导入模板这类二进制响应）。
    /// </summary>
    /// <remarks>
    /// 为什么要有它：界面里的 <c>/api/**</c> 调用都是服务端带 Bearer 令牌（<see cref="UiApiClient"/>），
    /// 浏览器里的 Cookie 只对 <c>/admin/**</c> 有效。所以“点导出直接 navigate 到 /api/...”在真实浏览器里
    /// 必然 401 —— 必须先在服务端把文件取成字节，再由 <c>/admin/api/transfer/*</c> 代理端点原样吐给浏览器。
    /// </remarks>
    public sealed class UiDownloadResult
    {
        /// <summary>文件内容</summary>
        public byte[] Bytes { get; init; } = [];

        /// <summary>响应里的 Content-Type（可能为空）</summary>
        public string? ContentType { get; init; }

        /// <summary>响应里的文件名（Content-Disposition，可能为空）</summary>
        public string? FileName { get; init; }
    }
}
