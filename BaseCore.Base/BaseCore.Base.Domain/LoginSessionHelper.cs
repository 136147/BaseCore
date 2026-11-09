using Furion;
using Furion.DataEncryption;
using Microsoft.AspNetCore.Http;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 登录链路公共逻辑（租户登录 <see cref="AuthService"/> 与平台登录 <see cref="PlatAuthService"/> 共用）
    /// <para>
    /// 两个入口的业务规则不同（谁能登录、角色/权限从哪张表取、Token 里放什么 claim），
    /// 但"设备类型归一化 → 复用同 IP 会话 → 踢掉旧会话 → 登出 → 刷新 Token 有效期"这段是同一套流程。
    /// 原来两边各抄一份，改一处漏一处（例如设备类型归一化就是补丁式地各加了一份），
    /// 现在收敛到这里，业务差异留在各自服务里。
    /// </para>
    /// </summary>
    internal static class LoginSessionHelper
    {
        /// <summary>
        /// RefreshToken 默认有效期（分钟）：7 天
        /// </summary>
        internal const int DefaultRefreshTokenMinutes = 7 * 24 * 60;

        /// <summary>
        /// 归一化登录设备类型：把未定义的枚举值（例如客户端传 0）纠正为 Web。
        /// <para>
        /// 登录缓存 Key、在线表、Token claim 三处必须使用同一个值，
        /// 否则后续每个请求都会因为 Key 对不上而查不到缓存、直接 401。
        /// </para>
        /// </summary>
        internal static DeviceTypeEnum NormalizeDeviceType(DeviceTypeEnum deviceType)
        {
            return Enum.IsDefined(typeof(DeviceTypeEnum), deviceType) ? deviceType : DeviceTypeEnum.Web;
        }

        /// <summary>
        /// 设备标识归一化：只接受 8~128 位的字母/数字/下划线/中划线，
        /// 避免客户端传任意字符串把 Redis Key 撑爆或在 Key 里注入分隔符。
        /// </summary>
        internal static string? NormalizeDeviceId(string? deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return null;

            var trimmed = deviceId.Trim();
            if (trimmed.Length is < 8 or > 128) return null;

            foreach (var ch in trimmed)
            {
                if (!char.IsLetterOrDigit(ch) && ch != '-' && ch != '_') return null;
            }

            return trimmed;
        }

        /// <summary>
        /// 服务端派生的设备指纹：同一个出口 IP + 同一个 User-Agent 视为同一台设备。
        /// <para>
        /// 客户端传的 DeviceId 是可伪造、也可故意省略的，所以「一台设备只允许一个账户」不能只依赖它；
        /// 指纹由服务端自己算，调用方无法省略，用来兜底防绕过。
        /// </para>
        /// </summary>
        internal static string? BuildDeviceFingerprint()
        {
            if (!AppSettingsConfigHelper.DeviceFingerprintEnabled) return null;

            var httpContext = App.HttpContext;
            if (httpContext == null) return null;

            var ip = HttpContextHelper.RequestIpv4;
            var userAgent = httpContext.Request.Headers.UserAgent.ToString();

            // 连 UA 都取不到时（非浏览器调用且没带 UA）不生成指纹，避免把所有这类调用当成同一台设备
            if (string.IsNullOrWhiteSpace(userAgent)) return null;

            var raw = $"{ip?.Trim()}|{userAgent.Trim()}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
            return "fp_" + Convert.ToHexString(hash)[..40].ToLowerInvariant();
        }

        /// <summary>
        /// 一次登录涉及的所有设备键：客户端设备标识（可选）+ 服务端指纹（必有）。
        /// </summary>
        internal static List<string> BuildDeviceKeys(string? deviceId)
        {
            var keys = new List<string>(2);

            var normalized = NormalizeDeviceId(deviceId);
            if (normalized != null)
            {
                keys.Add(normalized);
            }

            var fingerprint = BuildDeviceFingerprint();
            if (fingerprint != null && !keys.Contains(fingerprint))
            {
                keys.Add(fingerprint);
            }

            return keys;
        }

        /// <summary>
        /// 一台设备同时只允许登录一个账户：把同一设备（客户端标识 / 服务端指纹任一命中）上其他账户的登录缓存作废。
        /// 设备标识可省略（纯 API 调用），但指纹由服务端补齐，所以不会退化成「不检查」。
        /// </summary>
        internal static async Task<int> EnforceDeviceSingleAccountAsync(LoginCacheService loginCacheService, string? deviceId, string tenantId, decimal userId, DeviceTypeEnum deviceType, decimal onlineId)
        {
            var keys = BuildDeviceKeys(deviceId);
            if (keys.Count == 0) return 0;

            return await loginCacheService.EnforceDeviceSingleAccountAsync(keys, tenantId, userId, deviceType, onlineId);
        }

        /// <summary>
        /// 当前请求的 User-Agent（写在线表用；列宽 255，超长直接截断）
        /// </summary>
        internal static string? CurrentUserAgent()
        {
            var userAgent = App.HttpContext?.Request.Headers.UserAgent.ToString();
            if (string.IsNullOrWhiteSpace(userAgent)) return null;

            var trimmed = userAgent.Trim();
            return trimmed.Length <= 255 ? trimmed : trimmed[..255];
        }

        /// <summary>
        /// 登出：清登录缓存并同步把在线表置为离线
        /// </summary>
        /// <returns>登出前确实处于登录态时返回 <c>true</c></returns>
        /// <remarks>
        /// 这里<b>不能</b>因为「缓存已经不在」就直接 return：
        /// 被后登录的会话挤掉、被管理员强制下线、缓存自然过期，这几种情况登录缓存都没了，
        /// 但在线表里那一行仍然是 Online。以前先 <see cref="LoginCacheService.CheckIsLoginAsync"/> 再短路，
        /// 结果就是「先登出的那个浏览器不清理在线表」——登出接口什么也没做。
        /// 现在无论如何都走一次 <see cref="LoginCacheService.DelLoginCache"/>：
        /// 缓存还在就按缓存里的 OnlineId 下线；缓存没了就按令牌里的会话标识兜底下线。
        /// </remarks>
        internal static async Task<bool> LogoutAsync(LoginCacheService loginCacheService)
        {
            var wasLogin = await loginCacheService.CheckIsLoginAsync();

            await loginCacheService.DelLoginCache();

            return wasLogin;
        }

        /// <summary>
        /// 计算 RefreshToken 有效期（分钟）：优先取配置，配置缺失时回落 7 天
        /// </summary>
        /// <remarks>
        /// <c>JWTSettings:RfExpiredDay</c> 的单位是天，<c>RedisExpiredTime</c> 已换算成分钟（<c>RfExpiredDay * 24 * 60</c>），
        /// 而 <c>JWTEncryption.GenerateRefreshToken</c> 的第二个参数要求"分钟"。
        /// </remarks>
        internal static int RefreshTokenMinutes()
        {
            if (JWTConfigHelper.RfExpiredDay > 0)
            {
                var minutes = JWTConfigHelper.RedisExpiredTime;
                if (minutes > 0)
                {
                    return minutes;
                }
            }

            return DefaultRefreshTokenMinutes;
        }
    }
}
