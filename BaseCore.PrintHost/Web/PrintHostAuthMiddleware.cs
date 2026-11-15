using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace BaseCore.PrintHost.Web;

/// <summary>当前请求的登录身份（从 JWT 里解析出来的最小集合）。</summary>
public sealed class PrintHostIdentity
{
    /// <summary>HttpContext.Items 里的键。</summary>
    public const string ItemKey = "__printhost_identity";

    /// <summary>租户编码。</summary>
    public string TenantId { get; init; } = string.Empty;

    /// <summary>是否平台身份（<c>IsPlatformUser=true</c>）。</summary>
    public bool IsPlatformUser { get; init; }

    /// <summary>是否可跨租户查看（平台身份或租户 PLATFORM）。</summary>
    public bool CrossTenant => IsPlatformUser || string.Equals(TenantId, PrintHostOptions.DefaultPlatformTenantCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>用户 Id。</summary>
    public decimal? UserId { get; init; }

    /// <summary>用户名称。</summary>
    public string? UserName { get; init; }

    /// <summary>原始访问令牌。</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>取当前请求的身份（没有则返回 null）。</summary>
    public static PrintHostIdentity? From(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) ? value as PrintHostIdentity : null;

    /// <summary>从已验签的 claim 集合构造身份。</summary>
    public static PrintHostIdentity Create(System.Security.Claims.ClaimsPrincipal principal, string token)
    {
        decimal? userId = null;
        var idText = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                     ?? principal.FindFirst("UserId")?.Value;
        if (!string.IsNullOrWhiteSpace(idText) && decimal.TryParse(idText, out var id))
        {
            userId = id;
        }

        return new PrintHostIdentity
        {
            TenantId = PrintHostJwtValidator.GetTenantId(principal) ?? string.Empty,
            IsPlatformUser = PrintHostJwtValidator.IsPlatformUser(principal),
            UserId = userId,
            UserName = principal.Identity?.Name ?? principal.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value,
            Token = token
        };
    }

    /// <summary>取令牌的过期时间（用于 Cookie 过期时间）。</summary>
    public static DateTimeOffset? ExpiryUtc(System.Security.Claims.ClaimsPrincipal principal)
    {
        var exp = principal.FindFirst("exp")?.Value;
        if (!string.IsNullOrWhiteSpace(exp) && long.TryParse(exp, out var seconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        return null;
    }
}

/// <summary>
/// 把令牌写进「加密 Cookie」（ASP.NET Core Data Protection 加密，HttpOnly）。
/// 页面后续的接口请求会自动带上它，因此前端代码不需要自己保管令牌。
/// </summary>
public sealed class PrintHostTokenCookie
{
    /// <summary>Cookie 名称。</summary>
    public const string CookieName = "bc_printhost_token";

    private readonly IDataProtector _protector;

    /// <summary>构造。</summary>
    public PrintHostTokenCookie(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("BaseCore.PrintHost.Token.v1");
    }

    /// <summary>写入加密 Cookie。</summary>
    /// <remarks>
    /// 浏览器对单个 Cookie（名字 + 值）的上限是 4096 字节，超了整条丢弃。普通角色的令牌里
    /// PermissionIds / MenuIds 各是一长串雪花 Id（实测 3201 字符），DataProtection 加密再 Base64Url
    /// 之后必然越过 4KB —— 表现是「落会话成功、之后每个 /api/** 都 401」，前端按 401 回 /login，
    /// 桥又把人送回来，无限跳转直到撞上 BaseCore 的 IP 限流（429）。令牌是重复度极高的 JSON，
    /// 先 GZip 再加密只剩一半左右（3201 字符 → 1611 字节，Cookie 约 2.2KB），留足余量。
    /// </remarks>
    public void Write(HttpContext context, string token, DateTimeOffset? expiresUtc)
    {
        var payload = WebEncoders.Base64UrlEncode(_protector.Protect(Compress(Encoding.UTF8.GetBytes(token))));

        context.Response.Cookies.Append(CookieName, payload, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            Path = "/",
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Expires = expiresUtc ?? DateTimeOffset.UtcNow.AddHours(2)
        });
    }

    /// <summary>读出 Cookie 里的原始令牌（解不开时返回 null）。</summary>
    public string? Read(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var payload) || string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(Decompress(_protector.Unprotect(WebEncoders.Base64UrlDecode(payload))));
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>GZip 压缩（令牌是重复度很高的 JSON，压缩率约 50%）。</summary>
    private static byte[] Compress(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }

        return output.ToArray();
    }

    /// <summary>GZip 解压；升级前写下的老 Cookie 是明文，按魔数原样返回。</summary>
    private static byte[] Decompress(byte[] payload)
    {
        if (payload.Length < 2 || payload[0] != 0x1F || payload[1] != 0x8B)
        {
            return payload;
        }

        using var input = new MemoryStream(payload);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>清除 Cookie。</summary>
    public void Clear(HttpContext context)
    {
        context.Response.Cookies.Delete(CookieName, new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps
        });
    }
}

/// <summary>
/// 鉴权中间件：按「查询串 token → Authorization 头 → 加密 Cookie」的顺序取令牌并验签，
/// 校验通过后把身份放进 <see cref="PrintHostIdentity.ItemKey"/>。
/// </summary>
public sealed class PrintHostAuthMiddleware
{
    private readonly RequestDelegate _next;

    /// <summary>构造。</summary>
    public PrintHostAuthMiddleware(RequestDelegate next) => _next = next;

    /// <summary>执行。</summary>
    public async Task InvokeAsync(
        HttpContext context,
        PrintHostJwtValidator validator,
        PrintHostTokenCookie cookie,
        PrintHostSessionGuard sessionGuard)
    {
        var path = context.Request.Path;

        if (IsAnonymousPath(path))
        {
            await _next(context);
            return;
        }

        var queryToken = PrintHostJwtValidator.Normalize(context.Request.Query["token"].ToString());
        var headerToken = PrintHostJwtValidator.Normalize(context.Request.Headers.Authorization.ToString());
        var cookieToken = PrintHostJwtValidator.Normalize(cookie.Read(context));

        var fromQuery = queryToken.Length > 0;
        var token = fromQuery ? queryToken : headerToken.Length > 0 ? headerToken : cookieToken;

        var (ok, principal, error) = validator.Validate(token);
        if (!ok || principal is null)
        {
            // 页面（非 /api）不在这里拦：嵌入后台时是由 iframe 里的 JS 先发 bc-extapp-ready、
            // 再从地址栏 fragment / postMessage 拿会话令牌去落会话。若这里直接回 401 HTML，
            // 页面的 JS 根本没机会执行，令牌也就永远拿不到——表现就是 iframe 里只有一段「缺少访问令牌」。
            // 所以页面一律放行，由前端自己决定跳登录页还是等令牌；/api/** 仍然必须带有效令牌。
            if (!path.StartsWithSegments("/api"))
            {
                await _next(context);
                return;
            }

            await RejectAsync(context, path, error);
            return;
        }

        // 验签只说明「这张令牌是本系统签发的、还没过期」，说明不了「后台那边已经退出登录」。
        // /api/** 再过一道会话守卫：后台一退出，最多 SessionCheckSeconds 秒这里就回 401。
        if (path.StartsWithSegments("/api"))
        {
            var (alive, sessionMessage) = await sessionGuard.EnsureAsync(token, context.RequestAborted);
            if (!alive)
            {
                cookie.Clear(context);
                await RejectAsync(context, path, sessionMessage, loggedOut: true);
                return;
            }
        }

        var identity = PrintHostIdentity.Create(principal, token);
        context.Items[PrintHostIdentity.ItemKey] = identity;

        // 平台管理员从后台「设计/预览打印」进来时会带 ?tenant=：记住到本次退出登录为止，
        // 后续接口（列表/保存/复制/删除）都按这个租户隔离，刷新页面也不会退回「所有租户」。
        if (identity.IsPlatformUser)
        {
            var queryTenant = context.Request.Query["tenant"].ToString().Trim();
            if (!string.IsNullOrWhiteSpace(queryTenant))
            {
                context.Response.Cookies.Append(PrintCoreProxy.WorkTenantCookieName, queryTenant, new CookieOptions
                {
                    Path = "/",
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps
                });
            }
        }

        // 令牌是从地址栏/请求头带进来的：顺手写进加密 Cookie，并把它从地址栏移除
        var persist = fromQuery || (headerToken.Length > 0 && headerToken != cookieToken);
        if (persist)
        {
            cookie.Write(context, token, PrintHostIdentity.ExpiryUtc(principal));
        }

        if (fromQuery && HttpMethods.IsGet(context.Request.Method) && !path.StartsWithSegments("/api"))
        {
            var target = path + context.Request.QueryString.ToString()
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(part => !part.TrimStart('?').StartsWith("token=", StringComparison.OrdinalIgnoreCase))
                .Aggregate(string.Empty, (current, part) =>
                    current + (current.Length == 0 ? "?" : "&") + part.TrimStart('?'));

            context.Response.Redirect(target.Length == 0 ? path.ToString() : target);
            return;
        }

        await _next(context);
    }

    private static async Task RejectAsync(HttpContext context, PathString path, string? error, bool loggedOut = false)
    {
        var message = error ?? "访问令牌无效，请重新登录。";

        if (path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { ok = false, loggedOut, message });
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            $"""
             <!DOCTYPE html>
             <html lang="zh-CN"><head><meta charset="utf-8" /><title>未授权 - BaseCore 任务调度</title></head>
             <body style="font-family:system-ui,'Microsoft YaHei',sans-serif;padding:48px;line-height:1.8">
               <h2>未授权</h2>
               <p>{System.Net.WebUtility.HtmlEncode(message)}</p>
               <p><a href="/">前往登录页</a></p>
             </body></html>
             """);
    }

    private static bool IsAnonymousPath(PathString path)
    {
        if (!path.HasValue || path == "/")
        {
            return true;
        }

        return path.StartsWithSegments("/api/login")
               || path.StartsWithSegments("/api/session")
               || path.StartsWithSegments("/api/logout")
               || path.StartsWithSegments("/favicon.ico")
               || path.StartsWithSegments("/health");
    }
}
