using BaseCore.Admin.Infrastructure;
using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace BaseCore.Admin.Extensions
{
    /// <summary>
    /// 后台界面宿主接线（partial）—— 会话守卫 / 续登 / 登录票据组装。
    /// </summary>
    /// <remarks>从 <c>BaseCoreAdminExtensions.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class BaseCoreAdminExtensions
    {
        #region 会话守卫 / 续登 / 登录票据

        /// <summary>登录页自动恢复的防环路标记：自动跳过去又被踢回登录页时，短时间内不再自动跳</summary>
        private const string ResumeGuardCookie = "bc_resume";

        /// <summary>
        /// 写「自动续登已跳转」的防环路标记：会话刚失效时不会在登录页与首页之间反复弹。
        /// </summary>
        private static void AppendResumeGuardCookie(HttpContext ctx, string prefix)
        {
            ctx.Response.Cookies.Append(ResumeGuardCookie, "1", new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                Path = prefix,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromSeconds(20)
            });
        }

        /// <summary>
        /// 票据快到期时顺手续一次（滑动续期）：只在「剩余不到一半」时重签，避免每个页面请求都 Set-Cookie。
        /// </summary>
        /// <remarks>
        /// 会话本身由 Redis 里的界面会话决定（调用方刚校验过存在性），这里只处理 Cookie 票据的寿命；
        /// 重签用 <see cref="SignInSessionAsync"/>，顺带把 <c>ctx.User</c> 换成新的 claims，避免本次渲染还按旧票据跑。
        /// </remarks>
        private static async Task RenewSessionCookieIfNeededAsync(HttpContext ctx, BaseCoreAdminOptions options, string sessionId, UiSessionStore store)
        {
            var idleMinutes = Math.Max(5, options.SessionIdleMinutes);

            var auth = await ctx.AuthenticateAsync(UiAuthentication.Scheme);
            if (!auth.Succeeded || auth.Properties?.ExpiresUtc is null)
            {
                return;
            }

            var remaining = auth.Properties.ExpiresUtc.Value - DateTimeOffset.UtcNow;
            if (remaining > TimeSpan.FromMinutes(idleMinutes / 2.0))
            {
                return;
            }

            var session = await store.GetAsync(sessionId, ctx.RequestAborted);
            if (session is null)
            {
                return;
            }

            ctx.User = await SignInSessionAsync(ctx, options, sessionId, session);
        }

        /// <summary>
        /// 把一个界面会话写成登录 Cookie（登录端点与「按设备续登」共用这一份 claim 组装）。
        /// </summary>
        /// <remarks>
        /// 续登必须走这里重签 Cookie：只把浏览器跳到首页、而 Cookie 还是旧的那张死票时，
        /// 守卫下一次会按「未认证」把用户弹回登录页，表现就是「点继续进入没反应 / 反复回登录页」。
        /// </remarks>
        private static async Task<ClaimsPrincipal> SignInSessionAsync(HttpContext ctx, BaseCoreAdminOptions options, string sessionId, UiSession session)
        {
            var claims = new List<Claim>
            {
                new(UiClaims.SessionId, sessionId),
                new(ClaimTypes.NameIdentifier, session.UserId.ToString()),
                new(ClaimTypes.Name, session.Account ?? string.Empty),
                new(UiClaims.TenantId, session.TenantId),
                new(UiClaims.DeviceType, session.DeviceType.ToString()),
                new(UiClaims.IsPlatformUser, session.IsPlatformUser ? "true" : "false"),
                new(UiClaims.IsSuperAdmin, session.IsSuperAdmin ? "true" : "false")
            };

            foreach (var code in session.PermissionCodes.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                claims.Add(new Claim(UiAuthentication.PermissionClaim, code));
            }

            var identity = new ClaimsIdentity(claims, UiAuthentication.Scheme, ClaimTypes.Name, null);
            var principal = new ClaimsPrincipal(identity);
            await ctx.SignInAsync(UiAuthentication.Scheme, principal, new AuthenticationProperties
            {
                IsPersistent = false,
                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(Math.Max(5, options.SessionIdleMinutes))
            });

            return principal;
        }

        #endregion
    }
}
