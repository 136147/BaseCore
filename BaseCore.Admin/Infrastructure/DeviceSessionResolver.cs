using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 「这台设备现在登录着谁」——登录页据此决定要不要跳过登录。
    /// </summary>
    /// <param name="SessionId">界面会话 ID（Redis <c>UiSession:{sid}</c> 的键尾）</param>
    /// <param name="UserId">用户 ID</param>
    /// <param name="Account">登录账号</param>
    /// <param name="DisplayName">显示名（可能为空，界面按需回落账号）</param>
    /// <param name="TenantId">租户编码；平台用户是 <c>PLATFORM</c></param>
    /// <param name="TenantName">租户名称（可能为空）</param>
    /// <param name="IsPlatformUser">是否平台管理员身份（决定进平台区还是系统区）</param>
    /// <param name="HomePath">该身份对应的首页地址（已带路由前缀）</param>
    public sealed record DeviceSessionInfo(
        string SessionId,
        decimal UserId,
        string? Account,
        string? DisplayName,
        string TenantId,
        string? TenantName,
        bool IsPlatformUser,
        string HomePath);

    /// <summary>
    /// 按设备（<see cref="BaseCoreAdminOptions.DeviceCookieName"/>）恢复界面会话。
    /// </summary>
    /// <remarks>
    /// 只「读」不「写」：能不能免登录进入，最终由框架 API 说了算——
    /// 这里拿设备上记录的界面会话里的令牌去调一个 <c>[Authorize]</c> 的探活接口，
    /// 那个接口的判定就是 <c>JwtHandler</c> 的判定（Redis 登录缓存存在且令牌一致），
    /// 所以：探活 200 = 确实还在线，可以跳过登录；401 = 已被踢下线/令牌作废，必须回登录页。
    /// <para>
    /// 探活失败时会顺手清掉这台设备上的脏会话（Redis 里的界面会话 + 设备索引），
    /// 否则界面会一直拿着一个已经不存在的会话去恢复，登录页也用不了。
    /// </para>
    /// </remarks>
    public sealed class DeviceSessionResolver(
        UiSessionStore Store,
        UiApiClient Api,
        BaseCoreAdminOptions Options,
        ILogger<DeviceSessionResolver> Logger)
    {
        /// <summary>
        /// 读取这台设备上的在线会话；没有、已失效或关闭了自动恢复时返回 <c>null</c>。
        /// </summary>
        public async Task<DeviceSessionInfo?> ResolveAsync(HttpContext? http, CancellationToken cancellationToken = default)
        {
            if (http is null || !Options.ResumeDeviceSession)
            {
                return null;
            }

            var deviceId = http.Request.Cookies[Options.DeviceCookieName];
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return null;
            }

            var sessionId = await Store.GetDeviceSessionIdAsync(deviceId, cancellationToken);
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return null;
            }

            var session = await Store.GetAsync(sessionId, cancellationToken);
            if (session is null || string.IsNullOrWhiteSpace(session.Token))
            {
                await ClearAsync(deviceId, sessionId, cancellationToken);
                return null;
            }

            // 会话是否真的在线，只认框架 API 的答复（同源 JwtHandler 判定），不信任界面自己存的那份。
            var probe = await Api.PostWithTokenAsync<bool>("/api/Ui/SessionAlive", null, session.Token, cancellationToken);
            if (!probe.Succeeded)
            {
                Logger.LogInformation(
                    "设备 {DeviceId} 上的界面会话 {SessionId} 已失效（{Message}），清理后回登录页",
                    deviceId, sessionId, probe.Message);
                await ClearAsync(deviceId, sessionId, cancellationToken);
                return null;
            }

            var prefix = "/" + Options.RoutePrefix.Trim('/');
            var homePath = !string.IsNullOrWhiteSpace(session.HomePath) && session.HomePath.StartsWith('/')
                ? session.HomePath!
                : prefix + (session.IsPlatformUser ? "/plat/home" : "/home");
            return new DeviceSessionInfo(
                sessionId,
                session.UserId,
                session.Account,
                session.DisplayName,
                session.TenantId,
                session.TenantName,
                session.IsPlatformUser,
                homePath);
        }

        private async Task ClearAsync(string deviceId, string sessionId, CancellationToken cancellationToken)
        {
            try
            {
                await Store.RemoveAsync(sessionId, cancellationToken);
                await Store.UnbindDeviceAsync(deviceId, sessionId, cancellationToken);
            }
            catch (Exception ex)
            {
                // 清理失败不影响「让用户重新登录」这个结论，记一条就行
                Logger.LogWarning(ex, "清理设备 {DeviceId} 上的失效界面会话 {SessionId} 失败", deviceId, sessionId);
            }
        }
    }
}
