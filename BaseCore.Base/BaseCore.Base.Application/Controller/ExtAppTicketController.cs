using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Authorization;
using SqlSugar;
using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 外部应用票据（方案 A：一次性票据 + 会话交换）
    /// </summary>
    /// <remarks>
    /// 两个动作：
    /// <list type="number">
    /// <item><c>Create</c>：后台前端带会话令牌调用，按菜单的「所属应用」签发票据（60 秒、单次、绑定来源）；</item>
    /// <item><c>Exchange</c>：外部前端页面匿名调用，用票据换访问令牌（令牌只出现在响应体里，不进 URL、不进日志）。</item>
    /// </list>
    /// 动作名不带 Get/List/Add/Upd/Del 前缀，不会被权限码约定拦下；Exchange 整类匿名。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "外部应用票据", Description = "一次性票据换取访问令牌，供外部前端页面嵌入对接")]
    public class ExtAppTicketController(ISqlSugarClient Db, ExtAppTicketService TicketService) : IDynamicApiController
    {
        /// <summary>
        /// 兑换接口地址（相对当前站点，创建票据时回给调用方）
        /// </summary>
        private const string ExchangeUrl = "/api/ExtAppTicket/Exchange";

        /// <summary>
        /// 签发票据（需登录态）
        /// </summary>
        /// <param name="request">应用编码 + 菜单编码</param>
        /// <returns>票据与有效期</returns>
        public async Task<ExtAppTicketCreateResult> Create(ExtAppTicketCreateRequest request)
        {
            var token = ResolveBearerToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                throw Oops.Oh("缺少登录令牌，请先登录后再打开页面。");
            }

            var appCode = (request?.AppCode ?? string.Empty).Trim().ToLowerInvariant();
            var app = await ResolveAppAsync(appCode);
            var targetOrigin = app.Origin;

            var payload = new ExtAppTicketPayload
            {
                AppCode = appCode,
                MenuCode = string.IsNullOrWhiteSpace(request?.MenuCode) ? null : request!.MenuCode!.Trim(),
                TargetOrigin = targetOrigin,
                UserId = HttpContextHelper.UserId,
                UserName = App.User?.Identity?.Name,
                TenantId = HttpContextHelper.TenantId ?? string.Empty,
                Token = token!
            };

            var ticket = await TicketService.IssueAsync(payload);

            return new ExtAppTicketCreateResult
            {
                Ticket = ticket,
                ExpiresInSeconds = ExtAppTicketService.TicketTtlSeconds,
                TargetOrigin = targetOrigin,
                HomePath = app.HomePath,
                ExchangeUrl = ExchangeUrl,
                IssuedAt = payload.IssuedAt
            };
        }

        /// <summary>
        /// 兑换票据（匿名，仅接受票据绑定来源的请求）
        /// </summary>
        /// <param name="request">票据</param>
        /// <returns>访问令牌</returns>
        [AllowAnonymous]
        public async Task<ExtAppTicketExchangeResult> Exchange(ExtAppTicketExchangeRequest request)
        {
            var ticket = request?.Ticket?.Trim();
            if (string.IsNullOrWhiteSpace(ticket))
            {
                throw Oops.Oh("缺少票据：请从后台菜单里重新打开页面。");
            }

            var payload = await TicketService.ConsumeAsync(ticket);
            if (payload is null)
            {
                throw Oops.Oh("票据无效、已过期或已经使用过，请回到后台重新打开页面。");
            }

            // 来源校验：票据只能被签发时绑定的站点兑换（别的站点即使偷到票据也用不了）
            var requestOrigin = RequestOrigin();
            if (string.IsNullOrWhiteSpace(requestOrigin)
                || !string.Equals(NormalizeOrigin(requestOrigin), NormalizeOrigin(payload.TargetOrigin), StringComparison.OrdinalIgnoreCase))
            {
                throw Oops.Oh($"票据与请求来源不匹配（票据绑定 {payload.TargetOrigin}，本次来自 {requestOrigin ?? "未知"}）。");
            }

            return new ExtAppTicketExchangeResult
            {
                Token = payload.Token,
                TokenType = "Bearer",
                ExpiresInSeconds = ResolveTokenExpiresInSeconds(payload.Token),
                UserId = payload.UserId,
                UserName = payload.UserName,
                TenantId = payload.TenantId,
                AppCode = payload.AppCode,
                MenuCode = payload.MenuCode
            };
        }

        /// <summary>
        /// 解析票据绑定的来源与落点：外部应用取其地址的 scheme://host:port 与主页路径；
        /// 内部应用（或未配应用）取当前请求站点，落点 = 站点根。
        /// </summary>
        /// <remarks>
        /// 落点（<c>HomePath</c>）来自应用配置的「主页路径」：登录页只带应用编码（<c>/admin/login?app=printhost</c>）
        /// 时，后台靠它决定登录完 302 到哪个页面（打印服务 /print、任务调度 /jobs），
        /// 所以换主页只改应用配置，前端脚本与 appsettings 都不用动。
        /// </remarks>
        private async Task<ExtAppTarget> ResolveAppAsync(string appCode)
        {
            var siteOrigin = SiteOrigin();

            if (string.IsNullOrEmpty(appCode))
            {
                return new ExtAppTarget(siteOrigin, "/");
            }

            var app = await Db.Queryable<SysApp>()
                .NotDel()
                .WithTenant()
                .Where(x => x.Code == appCode)
                .FirstAsync();

            if (app is null)
            {
                throw Oops.Oh($"所属应用 {appCode} 不存在，请先到「应用配置」里添加。");
            }

            if (!app.IsEnabled)
            {
                throw Oops.Oh($"所属应用 {appCode} 已禁用，请先在「应用配置」里启用。");
            }

            var homePath = NormalizeHomePath(app.HomePath);

            if (string.IsNullOrWhiteSpace(app.Url))
            {
                return new ExtAppTarget(siteOrigin, homePath);
            }

            var url = app.Url.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var absolute))
            {
                // 内部前端是相对前缀（/admin 之类），和后台同源
                return new ExtAppTarget(siteOrigin, homePath);
            }

            if (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps)
            {
                throw Oops.Oh($"应用 {appCode} 的地址只支持 http/https，当前是 {absolute.Scheme}。");
            }

            return new ExtAppTarget(absolute.GetLeftPart(UriPartial.Authority), homePath);
        }

        /// <summary>
        /// 主页路径归一化：只接受站内相对路径（以单个 <c>/</c> 开头），其余一律退回站点根。
        /// </summary>
        /// <remarks>
        /// 这个值会被拼在应用地址后面 302 出去，所以必须在服务端收紧：拒绝 <c>//evil.com</c>、
        /// <c>/\evil.com</c>、带 scheme 的绝对地址与反斜杠（不然「应用配置」里填错一格就是开放重定向）。
        /// </remarks>
        private static string NormalizeHomePath(string? homePath)
        {
            var trimmed = (homePath ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return "/";
            }

            if (!trimmed.StartsWith('/')
                || trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("/\\", StringComparison.Ordinal)
                || trimmed.Contains("://", StringComparison.Ordinal)
                || trimmed.Contains('\\')
                || trimmed.Contains('\r')
                || trimmed.Contains('\n'))
            {
                return "/";
            }

            return trimmed;
        }

        /// <summary>
        /// 票据目标：站点来源 + 主页路径
        /// </summary>
        private sealed record ExtAppTarget(string Origin, string HomePath);

        /// <summary>
        /// 当前请求站点来源（scheme://host:port）
        /// </summary>
        private static string SiteOrigin()
        {
            var request = App.HttpContext?.Request;
            if (request is null)
            {
                return string.Empty;
            }

            return $"{request.Scheme}://{request.Host.Value}";
        }

        /// <summary>
        /// 本次请求的 Origin（没有就走 Referer 的站点部分）
        /// </summary>
        private static string? RequestOrigin()
        {
            var request = App.HttpContext?.Request;
            if (request is null)
            {
                return null;
            }

            var origin = request.Headers.Origin.ToString();
            if (!string.IsNullOrWhiteSpace(origin))
            {
                return origin;
            }

            var referer = request.Headers.Referer.ToString();
            if (Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
            {
                return refererUri.GetLeftPart(UriPartial.Authority);
            }

            return null;
        }

        /// <summary>
        /// 来源归一化：去掉结尾斜杠、转小写
        /// </summary>
        private static string NormalizeOrigin(string? origin)
            => (origin ?? string.Empty).Trim().TrimEnd('/').ToLowerInvariant();

        /// <summary>
        /// 取请求头里的 Bearer 令牌（后台前端调用 Create 时带的就是会话令牌）
        /// </summary>
        private static string? ResolveBearerToken()
        {
            var authorization = App.HttpContext?.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authorization))
            {
                return null;
            }

            const string prefix = "Bearer ";
            return authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? authorization[prefix.Length..].Trim()
                : authorization.Trim();
        }

        /// <summary>
        /// 从 JWT 的 exp 声明算剩余秒数；解析不了就返回 0（由调用方按“会话有效”处理）
        /// </summary>
        private static int ResolveTokenExpiresInSeconds(string token)
        {
            try
            {
                var parts = token.Split('.');
                if (parts.Length < 2)
                {
                    return 0;
                }

                var segment = parts[1].Replace('-', '+').Replace('_', '/');
                segment = segment.PadRight(segment.Length + ((4 - (segment.Length % 4)) % 4), '=');
                using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(segment)));
                if (!document.RootElement.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var seconds))
                {
                    return 0;
                }

                var remaining = seconds - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                return remaining <= 0 ? 0 : (int)Math.Min(remaining, int.MaxValue);
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }
}
