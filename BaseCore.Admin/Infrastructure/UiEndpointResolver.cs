using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 解析"界面 → 框架 API"的本地回环基地址。
    /// </summary>
    /// <remarks>
    /// Blazor 交互式渲染阶段没有 <c>HttpContext</c>（SignalR 连接建立后它就不存在了），
    /// 所以不能像普通中间件那样从请求里推地址。这里的取值顺序：
    /// ① 配置 <c>Ui:ApiBaseUrl</c>（部署到反向代理/容器时手工指定最稳）；
    /// ② Kestrel 监听的地址（自动把 <c>+</c>/<c>*</c> 换成本机回环）；
    /// ③ <c>http://127.0.0.1:5000</c> 兜底。
    /// </remarks>
    public sealed class UiEndpointResolver(IServiceProvider Provider)
    {
        private string? _cachedBaseUrl;

        /// <summary>取得形如 <c>http://127.0.0.1:5199</c> 的基地址（不含结尾斜杠）</summary>
        public string Resolve()
        {
            if (!string.IsNullOrWhiteSpace(_cachedBaseUrl))
            {
                return _cachedBaseUrl!;
            }

            var address = Provider.GetService<IServer>()?
                .Features.Get<IServerAddressesFeature>()?
                .Addresses
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

            _cachedBaseUrl = Normalize(address) ?? "http://127.0.0.1:5000";
            return _cachedBaseUrl!;
        }

        /// <summary>把监听地址规范成可回环访问的 http 基地址</summary>
        public static string? Normalize(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return null;
            }

            var value = address.Trim();

            // https 在生产环境常由反向代理终结，回环访问统一走 http，避免证书校验问题
            value = value.Replace("https://", "http://", StringComparison.OrdinalIgnoreCase);
            value = value.Replace("http://+:", "http://127.0.0.1:")
                         .Replace("http://*:", "http://127.0.0.1:")
                         .Replace("http://[::]:", "http://127.0.0.1:")
                         .Replace("http://0.0.0.0:", "http://127.0.0.1:");

            return value.TrimEnd('/');
        }
    }
}
