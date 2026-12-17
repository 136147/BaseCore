using BaseCore.Admin.Infrastructure;
using BaseCore.Shared;
using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace BaseCore.Admin.Extensions
{
    /// <summary>
    /// 后台界面宿主接线（partial）—— 端点辅助方法。
    /// </summary>
    /// <remarks>从 <c>BaseCoreAdminExtensions.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class BaseCoreAdminExtensions
    {
        #region 端点辅助方法

        /// <summary>Excel 的媒体类型（导入模板/导出文件都用它）</summary>
        public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>
        /// 解析导出代理带过来的筛选串（<c>key=value;key2=value2</c>），转成后端要的「列名 → 值」字典。
        /// </summary>
        /// <remarks>
        /// 值本身允许带模式前缀（<c>eq:</c> / <c>like:</c> / <c>in:</c>），这里不解释模式，
        /// 原样交给后端；值里的特殊字符由前端做过 <c>Uri.EscapeDataString</c>，
        /// 所以这里要还原，否则关键字里带 <c>;</c>/<c>=</c> 时会被拆坏。
        /// </remarks>
        private static Dictionary<string, string?> ParseTransferFilters(string? filters)
        {
            var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(filters))
            {
                return result;
            }

            foreach (var pair in filters.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = pair.IndexOf('=');
                if (index <= 0)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(pair[..index].Trim());
                var value = Uri.UnescapeDataString(pair[(index + 1)..].Trim());
                if (key.Length == 0 || value.Length == 0)
                {
                    continue;
                }

                result[key] = value;
            }

            return result;
        }

        /// <summary>
        /// 设备键归一化：只接受 8~128 位字母、数字、下划线、中划线（与框架侧 <c>LoginSessionHelper.NormalizeDeviceId</c>
        /// 的规则一致）。登录页的机器指纹形如 <c>mf_1a2b3c4d5e6f7a8b</c>，不合规的一律当没传。
        /// </summary>
        private static string? NormalizeDeviceKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();
            if (trimmed.Length is < 8 or > 128)
            {
                return null;
            }

            foreach (var ch in trimmed)
            {
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '-')
                {
                    return null;
                }
            }

            return trimmed;
        }

        /// <summary>
        /// 「免登录直进」桥的目标路径：只接受站内相对路径（必须以单个 <c>/</c> 开头）；没传返回 null。
        /// </summary>
        /// <remarks>
        /// 这个端点会 302 到外部应用，所以路径参数必须自己收紧：拒绝 <c>//evil.com</c>、
        /// <c>/\evil.com</c>、带 scheme 的绝对地址，否则就成了开放重定向。
        /// 返回 null 表示「调用方没指定」，此时由应用配置里的主页路径（<c>SYS_APP.HOMEPATH</c>）决定落点。
        /// </remarks>
        private static string? NormalizeSsoTargetPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var trimmed = path.Trim();
            if (!trimmed.StartsWith('/') || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("/\\", StringComparison.Ordinal))
            {
                return null;
            }

            return trimmed.Contains("://", StringComparison.Ordinal) ? null : trimmed;
        }

        /// <summary>
        /// 把站点地址归一成可比较的形式（去空白、去尾部斜杠、小写）。
        /// </summary>
        /// <remarks>
        /// 比较「应用配置里的地址」与「本次请求的站点」时必须同口径，
        /// 否则 <c>http://127.0.0.1:5399/</c> 与 <c>http://127.0.0.1:5399</c> 会被当成两个站点。
        /// </remarks>
        private static string NormalizeOrigin(string? origin)
        {
            return (origin ?? string.Empty).Trim().TrimEnd('/').ToLowerInvariant();
        }

        /// <summary>
        /// 外部应用的默认主页路径（与这几个应用在 <c>SYS_APP.HOMEPATH</c> 里的种子值一致）。
        /// </summary>
        /// <remarks>
        /// 免登录桥只服务自带的三个页面：打印服务 <c>/list</c>（模板列表）、任务调度 <c>/jobs</c>、
        /// 报表工作台 <c>/</c>（报表与看板列表，app.js 会自己归一到 <c>/reports</c>）。要落别的深链，
        /// 调用方用 <c>path=</c> 显式指定（<see cref="NormalizeSsoTargetPath"/> 会收紧）。
        /// 这些路径都是**服务内部路由**，前面已经由 <see cref="SideHostPaths.PublicBase"/> 带了固定段。
        /// </remarks>
        private static string ResolveSsoHomePath(string? appCode)
        {
            if (string.Equals(appCode, "jobhost", StringComparison.OrdinalIgnoreCase))
            {
                return "/jobs";
            }

            return string.Equals(appCode, "reporthost", StringComparison.OrdinalIgnoreCase) ? "/" : "/list";
        }

        /// <summary>
        /// 外部应用的对外基址：按应用编码取它自己的 PublicUrl，并补上固定段
        /// （<c>PrintHost:PublicUrl</c> → <c>/print</c>、<c>JobHost:PublicUrl</c> → <c>/job</c>、
        /// <c>ReportHost:PublicUrl</c> → <c>/report</c>），没配就用本机默认端口。
        /// </summary>
        /// <remarks>
        /// 免登录桥（<c>/admin/sso/extapp/auto</c>）用它拼目标地址；会话令牌拿不到时也用它退回该应用的登录页。
        /// 早先这里只读 <c>PrintHost:PublicUrl</c>：任务调度（jobhost）会被送去打印服务的登录页，
        /// 打印服务反过来又把人送回这座桥，看起来就是「点定时任务却打开打印服务」。
        /// 报表工作台（reporthost）同样必须有自己的分支：它没有登录页，退回时只能回后台登录页。
        /// </remarks>
        private static string ResolveSsoFallbackBase(IConfiguration configuration, string? appCode)
        {
            return string.Equals(appCode, "jobhost", StringComparison.OrdinalIgnoreCase)
                ? SideHostPaths.PublicBase(configuration, SideHostPaths.JobSection, SideHostPaths.Job, SideHostPaths.JobDefaultOrigin)
                : string.Equals(appCode, "reporthost", StringComparison.OrdinalIgnoreCase)
                    ? SideHostPaths.PublicBase(configuration, SideHostPaths.ReportSection, SideHostPaths.Report, SideHostPaths.ReportDefaultOrigin)
                    : SideHostPaths.PublicBase(configuration, SideHostPaths.PrintSection, SideHostPaths.Print, SideHostPaths.PrintDefaultOrigin);
        }

        /// <summary>
        /// 配置里原样的应用地址（<b>不补固定段</b>）：只用来判定「这个应用是不是本站自己」。
        /// </summary>
        /// <remarks>
        /// 判定必须区分两种形态：①配置成站点根（<c>http://127.0.0.1:5199</c>）= 内部前端，后台不该拼令牌；
        /// ②配置成同站点的子应用（<c>https://域名/print</c>，IIS 子应用）= 真的要带令牌跳过去。
        /// 所以先看配置里有没有路径：有路径一律当外部应用；没有路径再比 host。
        /// </remarks>
        private static string ResolveSsoConfiguredUrl(IConfiguration configuration, string? appCode)
        {
            var (key, fallback) = appCode switch
            {
                var code when string.Equals(code, "jobhost", StringComparison.OrdinalIgnoreCase)
                    => ("JobHost:PublicUrl", SideHostPaths.JobDefaultOrigin),
                var code when string.Equals(code, "reporthost", StringComparison.OrdinalIgnoreCase)
                    => ("ReportHost:PublicUrl", SideHostPaths.ReportDefaultOrigin),
                _ => ("PrintHost:PublicUrl", SideHostPaths.PrintDefaultOrigin)
            };
            var configured = configuration[key];
            return (string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim()).TrimEnd('/');
        }

        /// <summary>
        /// 登录成功后要回跳的站内路径（区域守卫写进 <c>/admin/login?returnUrl=…</c> 的那个值）。
        /// </summary>
        /// <remarks>
        /// <c>returnUrl</c> 来自浏览器（查询串 → 登录页隐藏域 → 登录表单），会直接决定 302 目标，
        /// 所以只认后台前缀下的相对路径：拒绝 <c>//evil.com</c>、<c>/\evil.com</c>、带 scheme 的绝对地址，
        /// 也拒绝登录页自身（否则登录成功又被打回表单，用户以为没登进去）。
        /// </remarks>
        private static string? NormalizeLoginReturnPath(string? returnUrl, string prefix)
        {
            if (string.IsNullOrWhiteSpace(returnUrl))
            {
                return null;
            }

            var trimmed = returnUrl.Trim();
            if (trimmed[0] != '/'
                || trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("/\\", StringComparison.Ordinal))
            {
                return null;
            }

            if (trimmed.Contains("://", StringComparison.Ordinal)
                || trimmed.Contains('\\')
                || trimmed.Contains('\r')
                || trimmed.Contains('\n'))
            {
                return null;
            }

            if (!trimmed.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // 后台根地址（/admin、/admin/）没有页面：把它当回跳目标只会得到一张 404。
            // 守卫以前会给根地址带上 returnUrl=%2Fadmin%2F，登录成功后照做就 404；
            // 现在两边都收口——这里当「没传」，守卫那边直接把根地址改投首页。
            if (trimmed.TrimEnd('/').Equals(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (trimmed.StartsWith(prefix + "/login", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith(prefix + "/plat-login", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith(prefix + "/api/login", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith(prefix + "/api/logout", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return trimmed;
        }

        /// <summary>
        /// 登录页带过来的「应用编码」（<c>/admin/login?app=printhost</c>）：只接受 <see cref="SysApp.Code"/> 的合法字符集。
        /// </summary>
        /// <remarks>
        /// 外部服务（打印服务 5399 / 任务调度 5299）的登录页只需要把应用编码带过来，
        /// 登录成功后按应用配置（<c>SYS_APP</c> 的地址 + 主页路径）跳过去，所以这里必须收紧：
        /// 只认小写字母、数字、下划线、中划线（与 <c>SysAppService</c> 的编码规则一致），
        /// 其余一律当没传——否则拼进 URL 就成了任意的跳转参数。
        /// </remarks>
        private static string? NormalizeLoginAppCode(string? appCode)
        {
            if (string.IsNullOrWhiteSpace(appCode))
            {
                return null;
            }

            var trimmed = appCode.Trim().ToLowerInvariant();
            if (trimmed.Length is 0 or > 20)
            {
                return null;
            }

            foreach (var ch in trimmed)
            {
                if (!char.IsAsciiLetterOrDigit(ch) && ch != '_' && ch != '-')
                {
                    return null;
                }
            }

            return trimmed[0] == '-' || trimmed[0] == '_' ? null : trimmed;
        }

        /// <summary>
        /// 本机回环主机名的另一写法（<c>127.0.0.1</c> ⇄ <c>localhost</c>），端口原样保留；其它主机返回 null。
        /// </summary>
        /// <remarks>
        /// 只在「免登录直进」桥里用：浏览器 Cookie 按主机名隔离，人在 <c>localhost</c> 登录过，
        /// 打印服务把浏览器送到 <c>127.0.0.1</c> 时那张 Cookie 带不过来，得换一个主机名再试一次。
        /// </remarks>
        private static string? AlternateLoopbackHost(HostString host)
        {
            var name = host.Host ?? string.Empty;
            var alternate = name switch
            {
                "127.0.0.1" => "localhost",
                "localhost" => "127.0.0.1",
                _ => null
            };

            if (alternate is null)
            {
                return null;
            }

            return host.Port is > 0 ? $"{alternate}:{host.Port.Value}" : alternate;
        }

        #endregion
    }
}
