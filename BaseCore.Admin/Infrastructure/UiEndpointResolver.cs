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
    /// ② Kestrel 监听的地址（同一进程同时监听 https 与 http 时**优先取 http**，原因见 <see cref="Resolve"/> 里的注释；
    /// 通配符主机换成本机回环）；
    /// ③ <c>http://127.0.0.1:5000</c> 兜底。
    /// </remarks>
    public sealed class UiEndpointResolver(IServiceProvider Provider)
    {
        /// <summary>服务还没起来时用的兜底地址（不缓存，下一次 Resolve 会重新取监听地址）</summary>
        private const string FallbackBaseUrl = "http://127.0.0.1:5000";

        private string? _cachedBaseUrl;

        /// <summary>取得形如 <c>http://127.0.0.1:5199</c> 的基地址（不含结尾斜杠）</summary>
        public string Resolve()
        {
            if (!string.IsNullOrWhiteSpace(_cachedBaseUrl))
            {
                return _cachedBaseUrl!;
            }

            // ① 显式配置优先：跨进程承载界面（例如独立打印服务 BaseCore.PrintHost 也跑这套后台界面、
            //    但数据在 BaseCore 进程里）时必须靠它，否则会解析成「本进程自己的监听地址」，
            //    所有 /api/** 请求都打到自己身上变成 404。
            var configured = Normalize(Provider.GetService<IConfiguration>()?["Ui:ApiBaseUrl"]);
            if (!string.IsNullOrWhiteSpace(configured))
            {
                _cachedBaseUrl = configured;
                return configured;
            }

            // ② 本进程监听地址。同一个进程常常同时监听 https 与 http（launchSettings 就是
            //    "https://localhost:30361;http://localhost:30362" 这个形状），必须优先挑 **http** 那条：
            //    那个 https 端口只做 TLS 握手，拿 http 去敲等于把明文请求发给 TLS 监听，
            //    Kestrel 读到非 TLS 字节会直接断连，客户端只能拿到
            //    HttpIOException: The response ended prematurely. (ResponseEnded)（客户端无法识别这是协议错配，
            //    报错看起来像「后端崩了/网络抖了」，实际是协议/端口错配）。
            //    历史实现取「第一个地址」并把 https:// 就地改写成同端口的 http://——改协议不改端口，
            //    而 ASP.NET Core 不会在 https 端口上同时提供明文监听，于是所有界面接口全部 502。
            var resolved = Provider.GetService<IServer>()?
                .Features.Get<IServerAddressesFeature>()?
                .Addresses
                .Select(Normalize)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .OrderBy(x => x!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                _cachedBaseUrl = resolved;
                return resolved;
            }

            // ③ 还没解析到监听地址（服务尚未启动完成）：不写入缓存，下一次调用重新取。
            return FallbackBaseUrl;
        }

        /// <summary>把监听地址规范成可回环访问的基地址（**保留原协议与端口**）</summary>
        /// <remarks>
        /// 协议不能改：<c>https://host:30361</c> 改成 <c>http://host:30361</c> 之后对端根本没有明文监听，
        /// 请求会以 <c>The response ended prematurely</c> 收场（见 <see cref="Resolve"/>）。
        /// 这里只做两件事：通配符主机换回环主机、去掉结尾斜杠。
        /// </remarks>
        public static string? Normalize(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return null;
            }

            var value = address.Trim();

            // 通配符监听（http://+:5199、https://0.0.0.0:5199、http://[::]:5199）换成回环主机：
            // https 用 localhost —— 证书按主机名签发，换成 127.0.0.1 会因名称不匹配校验失败；
            // http 用 127.0.0.1 —— 避免 localhost 先解析到 ::1 而 Kestrel 只监听 127.0.0.1。
            var isHttps = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            var loopback = isHttps ? "localhost" : "127.0.0.1";
            foreach (var wildcard in WildcardHosts)
            {
                value = value.Replace("://" + wildcard + ":", "://" + loopback + ":", StringComparison.OrdinalIgnoreCase);
            }

            return value.TrimEnd('/');
        }

        private static readonly string[] WildcardHosts = ["+", "*", "[::]", "0.0.0.0"];
    }
}
