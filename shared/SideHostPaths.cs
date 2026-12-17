// 边车服务（打印 / 报表 / 定时）的地址约定，唯一一份，由宿主与 BaseCore 共享编译（见各 csproj 的 Link 项）。
//
// 约定（2026-11-22 起，新增边车服务必须遵守）：
//   1) 每个边车服务有固定的路径段：打印 = /print、报表 = /report、定时 = /job。
//   2) 页面地址 = 站点 origin + 固定段 + 服务内路由，例如 http://127.0.0.1:5399/print/list、
//      https://域名/report/wizard、https://域名/job/jobs。独立端口、IIS 子应用、反向代理三种部署形态完全一致。
//   3) 宿主自己的 PathBase 默认就是固定段；配置里显式写 "PathBase": "" 才退化成根挂载（单服务独占域名时用）。
//   4) 配置里的 PublicUrl 只表示「对外 origin（可带路径）」，绝不能再拿来当 Kestrel 的监听地址
//      （Kestrel 不接受带路径的 listen url）；监听地址走 *Host:Urls，缺省时取 PublicUrl 的 origin。
using Microsoft.Extensions.Configuration;

namespace BaseCore.Shared;

/// <summary>边车服务的固定路径段与地址拼装。</summary>
public static class SideHostPaths
{
    /// <summary>打印服务固定路径段。</summary>
    public const string Print = "/print";

    /// <summary>报表服务固定路径段。</summary>
    public const string Report = "/report";

    /// <summary>定时服务固定路径段。</summary>
    public const string Job = "/job";

    /// <summary>打印服务配置节名。</summary>
    public const string PrintSection = "PrintHost";

    /// <summary>报表服务配置节名。</summary>
    public const string ReportSection = "ReportHost";

    /// <summary>定时服务配置节名。</summary>
    public const string JobSection = "JobHost";

    /// <summary>打印服务默认对外 origin。</summary>
    public const string PrintDefaultOrigin = "http://127.0.0.1:5399";

    /// <summary>报表服务默认对外 origin。</summary>
    public const string ReportDefaultOrigin = "http://127.0.0.1:5499";

    /// <summary>定时服务默认对外 origin。</summary>
    public const string JobDefaultOrigin = "http://127.0.0.1:5299";

    /// <summary>把 PathBase 归一成 "" 或 "/xxx"（去掉尾部斜杠）。</summary>
    public static string NormalizeBase(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = value.Trim();
        if (text == "/")
        {
            return string.Empty;
        }

        if (!text.StartsWith('/'))
        {
            text = "/" + text;
        }

        return text.TrimEnd('/');
    }

    /// <summary>
    /// 宿主应使用的 PathBase：配置显式给值就用它（空串 = 根挂载），没配则用固定段。
    /// 注意 IIS in-process 会自己写 PathBase，宿主中间件只在这个值为非空且宿主没给时补一次。
    /// </summary>
    public static string ResolvePathBase(IConfiguration configuration, string segment)
    {
        var raw = configuration["PathBase"];
        return raw is null ? NormalizeBase(segment) : NormalizeBase(raw);
    }

    /// <summary>从绝对地址里取 origin（scheme://host:port），取不到返回空串。</summary>
    public static string OriginOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Authority))
        {
            return string.Empty;
        }

        return $"{uri.Scheme}://{uri.Authority}";
    }

    /// <summary>从绝对地址里取路径（不含尾部斜杠），没有路径返回空串。</summary>
    public static string PathOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        return NormalizeBase(uri.AbsolutePath);
    }

    /// <summary>
    /// 服务的对外基地址 = origin + 固定段。PublicUrl 里已经带了路径（IIS 部署写的 /print）就沿用它，
    /// 只写 origin 时自动补固定段，所以两种配置形态都能得到同一个页面地址。
    /// </summary>
    public static string PublicBase(IConfiguration configuration, string section, string segment, string defaultOrigin)
    {
        var raw = configuration[$"{section}:PublicUrl"];
        var origin = OriginOf(raw);
        if (origin.Length == 0)
        {
            origin = OriginOf(defaultOrigin);
        }

        if (origin.Length == 0)
        {
            origin = defaultOrigin.TrimEnd('/');
        }

        var path = PathOf(raw);
        if (path.Length == 0)
        {
            path = NormalizeBase(segment);
        }

        return origin + path;
    }

    /// <summary>
    /// 子进程（随宿主启动时）的监听地址：优先 *Host:Urls；否则 PublicUrl 的 origin；再否则默认 origin。
    /// 绝不把带路径的 PublicUrl 直接当监听地址。
    /// </summary>
    public static string? ListenUrls(IConfiguration configuration, string section, string defaultOrigin)
    {
        var urls = configuration[$"{section}:Urls"];
        if (!string.IsNullOrWhiteSpace(urls))
        {
            return urls.Trim();
        }

        var origin = OriginOf(configuration[$"{section}:PublicUrl"]);
        if (origin.Length > 0)
        {
            return origin;
        }

        return OriginOf(defaultOrigin) is { Length: > 0 } fallback ? fallback : null;
    }

    /// <summary>把相对路径拼到基地址上；已经是绝对地址时原样返回。</summary>
    public static string Combine(string baseUrl, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return baseUrl;
        }

        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return baseUrl.TrimEnd('/') + "/" + path.TrimStart('/');
    }

    /// <summary>
    /// 发给浏览器的 BaseCore 站点基地址：同源时给站内根路径（"" 或 "/前缀"），跨源时给配置里的绝对地址。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 配置里的 <c>*Host:BaseCoreBaseUrl</c> 同时被两类调用方使用：服务端进程内调用（登录代理、会话校验）必须写绝对地址，
    /// 但它的值一旦原样发给浏览器就会出事 —— 用户从 <c>https://域名/print</c> 或 <c>http://192.168.1.10:5399</c> 进来，
    /// 浏览器却拿着配置里的 <c>http://127.0.0.1:8888</c> 去跳「退出登录」，落地就变成本机回环地址
    /// （2026-11-28 用户报的「退出登录后变成 127.0.0.1 / localhost」，真正的入口是域名）。
    /// </para>
    /// <para>
    /// 判定顺序：配置为空 → 用默认 origin；配置是相对路径（<c>/</c>、<c>/admin</c>）→ 原样返回（浏览器按当前站点解析，
    /// 任何入口地址都成立）；配置 origin 与当前请求 origin 相同 → 站内根路径；配置 origin 是本机回环而请求不是
    /// → 站内根路径（那个地址只对服务器自己有意义的进程内调用有用）；其余（配置指向另一个真实域名）→ 配置值。
    /// </para>
    /// <para>
    /// 站内根路径 = <see cref="PathBase"/> 去掉最后一段固定段（<c>/print</c> → ""、<c>/app/print</c> → "/app"）。
    /// 所以它要求子服务是「站点 + 固定段」的挂载形态（IIS 子应用、独立端口、反代都一样）；PathBase 为空且配置是回环地址时
    /// 已经无从推断站点根，只能退回配置值。
    /// </para>
    /// <para>
    /// <paramref name="explicitBrowserBaseUrl"/>（部署侧配置 <c>*Host:BrowserBaseUrl</c>）优先级最高，纯粹的逃生口：
    /// 子服务拆成独立端口/独立域名对外、反向代理不给 <c>PathBase</c>、或没配 <c>Security:KnownProxies</c> 导致
    /// <c>X-Forwarded-Proto</c> 不可信时，请求里根本读不出主应用站点，只能由部署方写死一个地址。
    /// 留空 = 完全按上面的推断走（同站/反代前缀形态不用配）。
    /// </para>
    /// </remarks>
    public static string BrowserBase(
        string? configuredBaseUrl,
        string defaultOrigin,
        string? requestScheme,
        string? requestHost,
        string? requestPathBase,
        string? explicitBrowserBaseUrl = null)
    {
        // 显式配置优先：部署方写死的「浏览器跳回主应用」地址，不做任何推断
        var explicitBase = (explicitBrowserBaseUrl ?? string.Empty).Trim();
        if (explicitBase.Length > 0)
        {
            return explicitBase.TrimEnd('/');
        }

        var configured = (configuredBaseUrl ?? string.Empty).Trim();
        if (configured.Length == 0)
        {
            configured = (defaultOrigin ?? string.Empty).Trim();
        }

        // 相对路径：原样交给浏览器（前导斜杠由调用方拼接）
        if (!IsHttpAbsolute(configured))
        {
            return configured.TrimEnd('/');
        }

        var configuredOrigin = OriginOf(configured);
        var requestOrigin = BuildOrigin(requestScheme, requestHost);
        if (configuredOrigin.Length == 0 || requestOrigin.Length == 0)
        {
            return configured.TrimEnd('/');
        }

        var pathBase = NormalizeBase(requestPathBase);

        // 同源：写最短的形式，换任何域名/端口/隧道进来都对
        if (string.Equals(configuredOrigin, requestOrigin, StringComparison.OrdinalIgnoreCase))
        {
            return SiteRootOfPathBase(pathBase);
        }

        // 配置是本机回环地址 = 只为服务器进程内调用准备的值，浏览器从别的地址进来时它没有意义
        if (IsLoopbackOrigin(configuredOrigin) && !IsLoopbackOrigin(requestOrigin) && pathBase.Length > 0)
        {
            return SiteRootOfPathBase(pathBase);
        }

        return configured.TrimEnd('/');
    }

    /// <summary>是不是 http/https 绝对地址（相对路径与其它 scheme 都算 false）。</summary>
    private static bool IsHttpAbsolute(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string BuildOrigin(string? scheme, string? host)
    {
        var schemeText = (scheme ?? string.Empty).Trim();
        var hostText = (host ?? string.Empty).Trim();
        return schemeText.Length == 0 || hostText.Length == 0 ? string.Empty : $"{schemeText}://{hostText}";
    }

    /// <summary>origin 是否指向本机回环（127.0.0.1 / localhost / ::1）。</summary>
    private static bool IsLoopbackOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.Trim('[', ']');
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
               || host.StartsWith("127.", StringComparison.Ordinal)
               || string.Equals(host, "::1", StringComparison.Ordinal);
    }

    /// <summary>站点根路径：子服务 PathBase 去掉最后一段固定段（/print → ""、/app/print → "/app"）。</summary>
    private static string SiteRootOfPathBase(string pathBase)
    {
        if (pathBase.Length == 0)
        {
            return string.Empty;
        }

        var index = pathBase.LastIndexOf('/');
        return index <= 0 ? string.Empty : pathBase[..index];
    }
}
