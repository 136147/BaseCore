using BaseCore.DBCore.Domain;

using BaseCore.Redis;
using Furion;
using Furion.DatabaseAccessor;
using Furion.DependencyInjection;
using LogHelper;
using Microsoft.AspNetCore.Http;
using SqlSugar.Extensions;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 登录缓存服务类
    /// </summary>
    public class LoginCacheService : RedisService
    {
        private const string LoginCacheKeyPrefix = "LoginCache:";
        private int CacheExpirationMinutes = 120; // 登录缓存过期时间，单位为分钟
        private readonly IOnlineSessionGateway OnlineSession;
        private readonly UserContextService UserContextService;

        /// <summary>
        /// 当前请求要操作的登录会话标识。
        /// </summary>
        /// <remarks>
        /// 登录流程签发令牌时由调用方显式设置（此时还没有身份 claim）；普通请求留空，
        /// 由 <see cref="ResolveSegment"/> 从令牌的 <see cref="TokenEnum.LoginSessionId"/> claim 里取。
        /// </remarks>
        public string? KeySegment { get; set; }
        public LoginCacheService(IOnlineSessionGateway onlineSession,
            UserContextService UserContextService) : base(AppSettingsConfigHelper.LoginDb)
        {
            this.UserContextService = UserContextService;
            OnlineSession = onlineSession;
            var cacheTime = JWTConfigHelper.RedisExpiredTime;
            if (cacheTime > 0)
            {
                cacheTime += 5; // 加多5分钟，可以给RfToken刷新
                CacheExpirationMinutes = cacheTime;
            }
        }

        #region 登录缓存

        /// <summary>
        /// 「最后活跃」节流键前缀：同一在线行在一个节流窗口内只写一次库
        /// </summary>
        private const string OnlineActiveKeyPrefix = "LoginCache:Active:";

        /// <summary>
        /// 节流窗口（秒）：界面上一次点击往往带出好几个并发请求，逐请求写库没有必要
        /// </summary>
        private const int OnlineActiveThrottleSeconds = 60;

        /// <summary>
        /// 刷新在线行的「最后活跃时间」。每个已认证接口调用都会调用一次（见 JwtHandler），
        /// 用 Redis SETNX 做节流：多实例共用同一个键，所以一个会话一分钟最多一次数据库 UPDATE，
        /// 单实例、多实例的行为一致，也不会因为界面轮询/心跳把 SYS_ONLINE 打爆。
        /// </summary>
        /// <param name="onlineId">在线行主键（登录缓存 TokenEnum.OnlineId）；老会话可能为 0，直接跳过</param>
        public async Task TouchOnlineActivityAsync(decimal onlineId)
        {
            if (onlineId <= 0)
            {
                return;
            }

            // S1-3：在线活跃跟踪可整体关闭（BaseCore:Modules:OnlineTracking=false）。
            // 只引用鉴权、不带底座表的服务可以关掉它，避免每个请求都往不存在的 SYS_ONLINE 上写。
            if (!BaseCoreRuntime.OnlineTrackingEnabled)
            {
                return;
            }

            try
            {
                var key = AppKeyScope.Scope($"{OnlineActiveKeyPrefix}{onlineId}");
                var accepted = await RedisDb.StringSetAsync(
                    key,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    TimeSpan.FromSeconds(OnlineActiveThrottleSeconds),
                    When.NotExists);

                if (!accepted)
                {
                    // 窗口内已经写过一次，跳过本次
                    return;
                }

                await OnlineSession.UpdLastActiveAsync(onlineId);
            }
            catch (Exception ex)
            {
                // 「最后活跃」只是统计信息，写失败绝不能影响这次接口调用
                LogSaveHelper.LogSaveError(ex, "[降级] 刷新在线用户最后活跃时间失败");
            }
        }

        /// <summary>
        /// 设置登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <param name="cacheData">缓存数据</param>
        public bool SetLoginCache<T>(T cacheData, bool keepTtl = true)
             where T : class
        {
            var key = GetCacheKey();

            return RedisDb.HashSetObject(key, cacheData, TimeSpan.FromMinutes(CacheExpirationMinutes));
        }

        /// <summary>
        /// 设置登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <param name="cacheData">缓存数据</param>
        public async Task<bool> SetLoginCacheAsync<T>(T cacheData, bool keepTtl = true)
            where T : class
        {
            var key = GetCacheKey();

            return await RedisDb.HashSetObjectAsync(key, cacheData, TimeSpan.FromMinutes(CacheExpirationMinutes));
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<T?> GetLoginCacheAsyncByUserInfo<T>(string TenantId, decimal userId, DeviceTypeEnum deviceType, string? segment = null)
            where T : class, new()
        {
            if (!string.IsNullOrWhiteSpace(segment))
            {
                return await RedisDb.HashGetObjectAsync<T>(GetCacheKey(TenantId, userId, deviceType, segment));
            }

            var data = await RedisDb.HashGetObjectAsync<T>(GetCacheKey(TenantId, userId, deviceType));
            if (data != null)
            {
                return data;
            }

            // 同一账号可能存在多份会话缓存（单点登录关闭时的多设备并存），任取一份可用会话
            var legacyKey = GetCacheKey(TenantId, userId, deviceType);
            foreach (var key in await GetUserSessionKeysAsync(TenantId, userId, deviceType))
            {
                if (string.Equals(key, legacyKey, StringComparison.Ordinal)) continue;

                var item = await RedisDb.HashGetObjectAsync<T>(key);
                if (item != null)
                {
                    return item;
                }
            }

            return null;
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<T?> GetLoginCacheAsync<T>()
            where T : class, new()
        {
            var segment = ResolveSegment(); if (string.IsNullOrWhiteSpace(segment)) { return null; } // 无会话段＝不存在「当前会话」，登录请求阶段不读历史缓存
            var key = GetCacheKey(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType, segment);

            var data = await RedisDb.HashGetObjectAsync<T>(key);
            if (data == null && segment != null)
            {
                // 兼容升级前签发、缓存还挂在旧 Key（没有会话段）上的会话
                data = await RedisDb.HashGetObjectAsync<T>(GetCacheKey(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType));
            }

            return data;
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public T? GetLoginCache<T>()
            where T : class, new()
        {
            var segment = ResolveSegment(); if (string.IsNullOrWhiteSpace(segment)) { return null; } // 无会话段＝不存在「当前会话」，登录请求阶段不读历史缓存
            var key = GetCacheKey(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType, segment);

            var data = RedisDb.HashGetObject<T>(key);
            if (data == null && segment != null)
            {
                data = RedisDb.HashGetObject<T>(GetCacheKey(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType));
            }

            return data;
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public bool CheckIsLogin()
        {
            var key = GetCacheKey();
            return KeyExists(key);
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<bool> CheckIsLoginAsync()
        {
            var key = GetCacheKey();
            return await KeyExistsAsync(key);
        }

        /// <summary>
        /// 删除登录缓存
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <param name="onlineId">在线行主键（0 表示从缓存里取；缓存也没有时按会话标识兜底下线）</param>
        /// <returns>缓存数据</returns>
        public async Task<bool> DelLoginCache(decimal onlineId = 0)
        {
            var key = GetCacheKey();
            var getCache = await RedisDb.HashGetObjectAsync<LoginCacheDto>(key);
            if (getCache != null)
            {
                onlineId = getCache.OnlineId;
                await DeleteKeyAsync(key);
            }

            if (onlineId > 0)
            {
                await OnlineSession.OfflineAsync(onlineId);
                return true;
            }

            // 缓存已经不在了（例如被后登录的会话挤掉）：仍然要按令牌里的会话标识把在线行置离线，
            // 否则「先登出的那个浏览器」的在线行会一直挂在在线列表里（用户看到的现象就是“登出不清理在线表”）。
            var sessionId = ResolveSegment();
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                await OnlineSession.OfflineBySessionAsync(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType, sessionId);
            }

            return true;
        }

        /// <summary>
        /// 检查是否该用户和设备是在线状态
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<bool> CheckIsUserOnline(decimal id)
        {
            return await OnlineSession.CheckIdExistAsync(id);
        }

        /// <summary>
        /// 获取用户在线信息
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<SysOnlineOutDto> GetOnlineById(decimal id)
        {
            return await OnlineSession.GetByIdAsync(id);
        }

        #endregion

        #region 更新用户token

        /// <summary>
        /// 更新用户缓存的token
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <param name="token"></param>
        /// <param name="refreshAccessToken"></param>
        /// <returns></returns>
        public bool UpdUserToken(string token, string refreshAccessToken)
        {
            var key = GetCacheKey();

            var isExist = CheckIsLogin();
            if (isExist)
            {
                var onlineId = RedisDb.HashGetField<decimal>(key, TokenEnum.OnlineId);

                // 刷新次数上限：<=0 表示不限制。
                // 早期固定 10 次，配合 10 分钟的访问令牌，等于“连续在线约 100 分钟就被强制下线”，
                // 表现为“令牌好像没有自动刷新、忽然要求重新登录”，所以改成可配置且默认给足余量。
                var refreshLimit = AppSettingsConfigHelper.UserTokenRfTime;
                var rfTokenNums = RedisDb.HashGetField<int>(key, TokenEnum.RfTokenNums);
                if (refreshLimit > 0 && rfTokenNums > refreshLimit)
                {
                    // 清空缓存和在线登录表
                    _ = OnlineSession.OfflineAsync(onlineId);
                    RedisDb.KeyDelete(key);
                    LogSaveHelper.LogSysData($"强制下线", $"用户({UserContextService.UserId})，设备({UserContextService.DeviceType})Token缓存刷新次数({refreshLimit})到期，强制下线");
                    return false;
                }

                RedisDb.HashIncrement(key, TokenEnum.RfTokenNums);

                // 更新Token和RefreshAccessToken
                Dictionary<string, string> args = new Dictionary<string, string>();
                args.Add(TokenEnum.Token, token);
                args.Add(TokenEnum.RefreshToken, refreshAccessToken);
                args.Add(TokenEnum.RefreshTokenTime, OnlineSession.GetDatabaseTime().ToDString());

                HashSetBatch(key, args);

                SetKeyExpiry(key, CacheExpirationMinutes * 60);

                // 更新在线用户表Token
                // var onlineId = HashGet(key, TokenEnum.OnlineId);
                _ = OnlineSession.UpdTokenAsync(onlineId.ToDecimal(), token, refreshAccessToken);
            }

            return true;
        }

        /// <summary>
        /// 更新用户缓存的token
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <param name="token"></param>
        /// <param name="refreshAccessToken"></param>
        /// <returns></returns>
        public async Task<bool> UpdUserTokenAsync(string token, string refreshAccessToken)
        {
            var key = GetCacheKey();

            var isExist = await CheckIsLoginAsync();
            if (isExist)
            {
                // 更新Token和RefreshAccessToken
                Dictionary<string, string> args = new Dictionary<string, string>();
                args.Add(TokenEnum.Token, token);
                args.Add(TokenEnum.RefreshToken, refreshAccessToken);

                await HashSetBatchAsync(key, args);

                // 更新在线用户表Token
                var onlineId = HashGet(key, TokenEnum.OnlineId);
                await SetKeyExpiryAsync(key, CacheExpirationMinutes * 60);
                await OnlineSession.UpdTokenAsync(onlineId.ToDecimal(), token, refreshAccessToken);
            }

            return true;
        }

        /// <summary>
        /// 按“租户 + 用户 + 设备”直接更新缓存里的令牌（主动续期用）
        /// </summary>
        /// <remarks>
        /// 与 <see cref="UpdUserTokenAsync"/> 的区别：那个方法靠 <c>HttpContext</c> 里的身份 claim 拼缓存键，
        /// 只能用在“已经通过认证、能拿到当前用户”的请求里；续期接口是匿名的（访问令牌可能已过期），
        /// 身份只能从令牌载荷里解析出来，所以这里显式传入三个维度。
        /// </remarks>
        /// <param name="tenantId">租户编码</param>
        /// <param name="userId">用户主键</param>
        /// <param name="deviceType">设备类型</param>
        /// <param name="token">新的访问令牌</param>
        /// <param name="refreshToken">新的刷新令牌</param>
        /// <returns>缓存存在并更新成功返回 true；会话已失效返回 false</returns>
        public async Task<bool> UpdateTokenByUserInfoAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string token, string? refreshToken, string? segment = null)
        {
            if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0 || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            var key = GetCacheKey(tenantId, userId, deviceType, segment);
            if (!await KeyExistsAsync(key))
            {
                // 缓存已经不存在：会话已登出/被挤下线/超过缓存有效期，续期没有意义
                return false;
            }

            var args = new Dictionary<string, string>
            {
                [TokenEnum.Token] = token,
                [TokenEnum.RefreshToken] = refreshToken ?? string.Empty,
                [TokenEnum.RefreshTokenTime] = OnlineSession.GetDatabaseTime().ToDString()
            };

            await HashSetBatchAsync(key, args);
            await SetKeyExpiryAsync(key, CacheExpirationMinutes * 60);

            try
            {
                var onlineId = RedisDb.HashGetField<decimal>(key, TokenEnum.OnlineId);
                if (onlineId > 0)
                {
                    await OnlineSession.UpdTokenAsync(onlineId, token, refreshToken ?? string.Empty);
                }
                else
                {
                    // 老会话的登录缓存里没带在线行主键：按「租户 + 用户 + 设备 + 会话段」兜底。
                    // 少了这步，刷新令牌之后 SYS_ONLINE 里还是旧令牌，
                    // 「在线用户」按新令牌查不到这次会话，看着像刷新没生效。
                    await OnlineSession.UpdTokenBySessionAsync(tenantId, userId, deviceType, segment, token, refreshToken ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                // 在线表只用于在线统计与审计，更新失败不应该阻塞令牌续期
                LogSaveHelper.LogSaveError(ex, "[降级] 主动续期-更新在线表令牌失败");
            }

            return true;
        }

        /// <summary>
        /// 重置用户Token过期时间
        /// </summary>
        /// <returns></returns>
        public async Task<bool> ReSetLoginCacheTTL()
        {
            var key = GetCacheKey();
            await SetKeyExpiryAsync(key, CacheExpirationMinutes * 60);
            return true;
        }

        #endregion

        #region 请求头返回Token和RfToken

        /// <summary>
        /// 请求头返回Token和RfToken
        /// </summary>
        /// <param name="token"></param>
        /// <param name="tfToken"></param>
        /// <returns></returns>
        public async Task<bool> SetHeaderToken(string token, string tfToken)
        {
            App.HttpContext.Response.OnStarting(() =>
            {
                App.HttpContext.Response.Headers.Append(TokenEnum.TokenHeader, token);
                App.HttpContext.Response.Headers.Append(TokenEnum.RfTokenHeader, tfToken);

                return Task.CompletedTask;
            });

            return true;
        }

        #endregion

        #region 设备级单账号（一台设备同时只允许登录一个账户）

        /// <summary>
        /// 设备索引前缀：一台设备（浏览器 / App 安装实例）一个 Key，记录该设备上允许存在的登录会话。
        /// 同一台设备上再次登录其他账户时，先按这份索引作废旧账户的登录缓存与在线行。
        /// </summary>
        private const string LoginDeviceKeyPrefix = "LoginDevice:";

        /// <summary>
        /// 设备索引里的一条登录会话引用
        /// </summary>
        public sealed class LoginDeviceSession
        {
            /// <summary>租户ID（与登录缓存 Key 中的租户一致，平台管理为 PLATFORM）</summary>
            public string TenantId { get; set; } = string.Empty;

            /// <summary>用户ID</summary>
            public decimal UserId { get; set; }

            /// <summary>设备类型</summary>
            public DeviceTypeEnum DeviceType { get; set; }

            /// <summary>在线表主键</summary>
            public decimal OnlineId { get; set; }
        }

        /// <summary>设备索引 Key</summary>
        private static string GetDeviceKey(string deviceId) => AppKeyScope.Scope($"{LoginDeviceKeyPrefix}{deviceId}");

        /// <summary>
        /// 读取设备上记录的所有登录会话
        /// </summary>
        public async Task<List<LoginDeviceSession>> GetDeviceSessionsAsync(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return new List<LoginDeviceSession>();

            var sessions = await GetObjectAsync<List<LoginDeviceSession>>(GetDeviceKey(deviceId));
            return sessions ?? new List<LoginDeviceSession>();
        }

        /// <summary>
        /// 写入设备索引（过期时间与登录缓存一致）
        /// </summary>
        public async Task SaveDeviceSessionsAsync(string deviceId, List<LoginDeviceSession> sessions)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return;

            await SetObjectAsync(GetDeviceKey(deviceId), sessions ?? new List<LoginDeviceSession>(), CacheExpirationMinutes * 60);
        }

        /// <summary>
        /// 一台设备只允许一个账户：登录成功后把「同设备上其他账户」的登录会话全部作废。
        /// 作废 = 删掉对方的登录缓存（鉴权唯一依据，对方下一个请求即 401）+ 在线表置离线，
        /// 然后把自己的会话写进设备索引（同一账户的历史会话收敛为最新一条）。
        /// </summary>
        /// <param name="deviceIds">
        /// 设备键列表（已归一化）：客户端设备标识 + 服务端指纹。
        /// 客户端标识可伪造/省略，指纹由服务端派生，两者任一命中都要作废，避免绕过。
        /// </param>
        /// <param name="tenantId">当前登录租户（与登录缓存 Key 一致）</param>
        /// <param name="userId">当前登录用户</param>
        /// <param name="deviceType">当前设备类型</param>
        /// <param name="onlineId">当前会话的在线表主键</param>
        /// <returns>被作废的会话数量（同一会话被多个设备键命中时只算一次）</returns>
        public async Task<int> EnforceDeviceSingleAccountAsync(IReadOnlyList<string> deviceIds, string tenantId, decimal userId, DeviceTypeEnum deviceType, decimal onlineId)
        {
            if (deviceIds == null || deviceIds.Count == 0) return 0;

            var revoked = 0;
            var revokedAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var deviceId in deviceIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var sessions = await GetDeviceSessionsAsync(deviceId);
                var kept = new List<LoginDeviceSession>();

                foreach (var item in sessions)
                {
                    // 同一账户（同租户 + 同用户）的旧会话保留：同账户多端是否互踢由「单点登录」开关决定
                    if (string.Equals(item.TenantId, tenantId, StringComparison.OrdinalIgnoreCase) && item.UserId == userId)
                    {
                        continue;
                    }

                    var accountKey = $"{item.TenantId}|{item.UserId}|{item.DeviceType}";
                    if (!revokedAccounts.Add(accountKey))
                    {
                        continue;
                    }

                    // 该账户可能有多份会话缓存（单点登录关闭时的多设备并存），全部作废
                    revoked += await RevokeUserSessionsAsync(item.TenantId, item.UserId, item.DeviceType, null);
                }

                kept.Add(new LoginDeviceSession
                {
                    TenantId = tenantId,
                    UserId = userId,
                    DeviceType = deviceType,
                    OnlineId = onlineId
                });

                await SaveDeviceSessionsAsync(deviceId, kept);
            }

            return revoked;
        }

        #endregion

        /// <summary>
        /// 获取当前请求登录会话标识：优先用调用方显式设置的，其次取令牌 claim。
        /// </summary>
        private string? ResolveSegment()
        {
            if (!string.IsNullOrWhiteSpace(KeySegment))
            {
                return KeySegment!.Trim();
            }

            var claim = App.User?.FindFirst(TokenEnum.LoginSessionId)?.Value;
            return string.IsNullOrWhiteSpace(claim) ? null : claim.Trim();
        }

        /// <summary>
        /// 获取缓存Key
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        private string GetCacheKey()
        {
            return GetCacheKey(UserContextService.TenantId, UserContextService.UserId, UserContextService.DeviceType, ResolveSegment());
        }

        /// <summary>
        /// 读取某个会话在登录缓存里的剩余有效期（换算成绝对时间）。
        /// </summary>
        /// <remarks>
        /// 在线用户页的「过期时间」列用它：登录缓存是滑动过期的（每次调接口都会续期），
        /// 所以这里把 TTL 换成绝对时间；键已经不在了（登出 / 被挤下线 / 空闲超时）返回 null。
        /// </remarks>
        public DateTime? GetSessionExpireAt(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? segment = null)
        {
            if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0)
            {
                return null;
            }

            try
            {
                var key = GetCacheKey(tenantId, userId, deviceType, segment);
                var ttl = RedisDb.KeyTimeToLive(key);
                return ttl is null || ttl.Value <= TimeSpan.Zero ? null : DateTime.Now.Add(ttl.Value);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 获取缓存Key
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        private string GetCacheKey(string TenantId, decimal UserId, DeviceTypeEnum DeviceType, string? segment = null)
        {
            // 前缀:租户:用户ID:设备类型[:会话]
            // 2026-11 起整体套一层应用前缀（配置 AppCode），见 AppKeyScope：
            // 同机多应用共用一个 Redis 时，「同租户同用户」的会话才不会互相覆盖。
            var key = AppKeyScope.Scope($"{LoginCacheKeyPrefix}{TenantId}:{UserId}:{DeviceType.ToString()}");

            return string.IsNullOrWhiteSpace(segment) ? key : $"{key}:{segment!.Trim()}";
        }

        /// <summary>
        /// 同一账号在某一「租户 + 设备类型」下的所有登录缓存键（含升级前没有会话段的历史键）。
        /// </summary>
        private async Task<List<string>> GetUserSessionKeysAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType)
        {
            var keys = new List<string>();

            var legacyKey = GetCacheKey(tenantId, userId, deviceType);
            keys.Add(legacyKey);

            try
            {
                // 扫描同一账号的其它会话键（升级前的历史会话没有会话段，所以上面还要带上 legacyKey）
                // 注意：必须用当前登录库（LoginDb）上的 SCAN；RedisService.GetKeysAsync 扫的是默认库，登录缓存在独立库里会扫不到
                var pattern = $"{legacyKey}:*";
                long cursor = 0;
                do
                {
                    var result = await RedisDb.ExecuteAsync("SCAN", cursor.ToString(), "MATCH", pattern, "COUNT", "500");
                    if (result.IsNull)
                    {
                        break;
                    }

                    var parts = (StackExchange.Redis.RedisResult[])result!;
                    if (parts == null || parts.Length < 2)
                    {
                        break;
                    }

                    cursor = (long)parts[0];
                    var batch = (StackExchange.Redis.RedisResult[])parts[1];
                    if (batch != null)
                    {
                        foreach (var item in batch)
                        {
                            var key = item.ToString();
                            if (!string.IsNullOrWhiteSpace(key))
                            {
                                keys.Add(key);
                            }
                        }
                    }
                } while (cursor != 0);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 扫描同账号登录缓存失败");
            }

            return keys;
        }

        /// <summary>
        /// 作废某账号在「租户 + 设备类型」下的登录会话。
        /// </summary>
        /// <param name="tenantId">租户编码（平台管理为 PLATFORM）</param>
        /// <param name="userId">用户主键</param>
        /// <param name="deviceType">设备类型</param>
        /// <param name="keepSegment">
        /// 要保留的会话标识；传 null 表示全部作废（设备级单账号、同设备换账户时使用）。
        /// </param>
        /// <returns>被作废的会话数量</returns>
        public async Task<int> RevokeUserSessionsAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? keepSegment)
        {
            if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0)
            {
                return 0;
            }

            var revoked = 0;
            var keep = string.IsNullOrWhiteSpace(keepSegment) ? null : keepSegment!.Trim();

            foreach (var key in await GetUserSessionKeysAsync(tenantId, userId, deviceType))
            {
                if (keep != null && key.EndsWith($":{keep}", StringComparison.Ordinal))
                {
                    // 当前这次登录的会话，保留
                    continue;
                }

                var cache = await RedisDb.HashGetObjectAsync<LoginCacheDto>(key);
                await DeleteKeyAsync(key);

                if (cache?.OnlineId > 0)
                {
                    await OnlineSession.OfflineAsync(cache.OnlineId);
                }

                revoked++;
            }

            return revoked;
        }

        /// <summary>
        /// 把某账号所有在线会话里的权限码刷成最新（角色授权变更后立即生效）
        /// </summary>
        /// <remarks>
        /// <para>
        /// 接口级授权只比对登录缓存里的权限码快照（<c>JwtHandler</c> 不查库），所以角色授权一改，
        /// 已登录用户的会话必须就地刷新，否则要等重新登录才生效——用户看到的报错是
        /// 「未授权访问接口 sys_print_template:upd，请联系管理员授权」，而库里其实已经授权了。
        /// 权限回收同理：不刷新等于旧会话还能继续用被收回的权限。
        /// </para>
        /// <para>
        /// 只改 <c>PermissionCodes</c> 一个字段：整条缓存重写会顺带重置滑动过期时间，
        /// 也会把并发写入的令牌/在线行覆盖回旧值（见 <c>HashUpdateJsonFieldAsync</c> 的说明）。
        /// </para>
        /// </remarks>
        /// <param name="tenantId">租户编码（平台管理为 PLATFORM）</param>
        /// <param name="userId">用户主键</param>
        /// <param name="permissionCodes">最新权限码（可空，空表示该账号已无任何授权）</param>
        /// <returns>被刷新的会话数量</returns>
        public async Task<int> RefreshUserPermissionCodesAsync(string tenantId, decimal userId, IEnumerable<string>? permissionCodes)
        {
            if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0)
            {
                return 0;
            }

            var codes = (permissionCodes ?? Enumerable.Empty<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updated = 0;

            foreach (var deviceType in Enum.GetValues<DeviceTypeEnum>())
            {
                foreach (var key in await GetUserSessionKeysAsync(tenantId, userId, deviceType))
                {
                    // 历史键（没有会话段）可能根本不存在，KeyExists 先挡掉，避免白白造出一条空 Hash
                    if (!await RedisDb.KeyExistsAsync(key))
                    {
                        continue;
                    }

                    await RedisDb.HashUpdateJsonFieldAsync(key, nameof(LoginCacheDto.PermissionCodes), codes);
                    updated++;
                }
            }

            return updated;
        }

    }
}
