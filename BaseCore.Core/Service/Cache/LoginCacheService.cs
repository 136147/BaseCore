using BaseCore.DBCore.Domain;

using BaseCore.Redis;
using Furion;
using Furion.DatabaseAccessor;
using Furion.DependencyInjection;
using LogHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using SqlSugar.Extensions;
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
        private readonly SysOnlineService SysOnlineService;
        private readonly UserContextService UserContextService;
        public LoginCacheService(SysOnlineService sysOnlineService,
            UserContextService UserContextService) : base(AppSettingsConfigHelper.LoginDb)
        {
            this.UserContextService = UserContextService;
            SysOnlineService = sysOnlineService;
            var cacheTime = JWTConfigHelper.RedisExpiredTime;
            if (cacheTime > 0)
            {
                cacheTime += 5; // 加多5分钟，可以给RfToken刷新
                CacheExpirationMinutes = cacheTime;
            }
        }

        #region 登录缓存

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
        public async Task<T?> GetLoginCacheAsyncByUserInfo<T>(string TenantId, decimal userId, DeviceTypeEnum deviceType)
            where T : class, new()
        {
            var key = GetCacheKey(TenantId, userId, deviceType);
            return await RedisDb.HashGetObjectAsync<T>(key);
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<T?> GetLoginCacheAsync<T>()
            where T : class, new()
        {
            var key = GetCacheKey();
            return await RedisDb.HashGetObjectAsync<T>(key);
        }

        /// <summary>
        /// 获取登录缓存数据
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public T? GetLoginCache<T>()
            where T : class, new()
        {
            var key = GetCacheKey();
            return RedisDb.HashGetObject<T>(key);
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
                await SysOnlineService.Offline(onlineId);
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
            return await SysOnlineService.CheckIdExistAsync(id);
        }

        /// <summary>
        /// 获取用户在线信息
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <returns>缓存数据</returns>
        public async Task<SysOnlineOutDto> GetOnlineById(decimal id)
        {
            return await SysOnlineService.GetByIdAsync(id);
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

                var rfTokenNums = RedisDb.HashGetField<int>(key, TokenEnum.RfTokenNums);
                if (rfTokenNums > AppSettingsConfigHelper.UserTokenRfTime)
                {
                    // 清空缓存和在线登录表
                    SysOnlineService.Offline(onlineId);
                    RedisDb.KeyDelete(key);
                    LogSaveHelper.LogSysData($"强制下线", $"用户({UserContextService.UserId})，设备({UserContextService.DeviceType})Token缓存刷新次数({AppSettingsConfigHelper.UserTokenRfTime})到期，强制下线");
                    return false;
                }

                RedisDb.HashIncrement(key, TokenEnum.RfTokenNums);

                // 更新Token和RefreshAccessToken
                Dictionary<string, string> args = new Dictionary<string, string>();
                args.Add(TokenEnum.Token, token);
                args.Add(TokenEnum.RefreshToken, refreshAccessToken);
                args.Add(TokenEnum.RefreshTokenTime, SysOnlineService.Db.GetDate().ToDString());

                HashSetBatch(key, args);

                SetKeyExpiry(key, CacheExpirationMinutes * 60);

                // 更新在线用户表Token
                // var onlineId = HashGet(key, TokenEnum.OnlineId);
                SysOnlineService.UpdToken(onlineId.ToDecimal(), token, refreshAccessToken);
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
                await SysOnlineService.UpdTokenAsync(onlineId.ToDecimal(), token, refreshAccessToken);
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

        /// <summary>
        /// 获取缓存Key
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        private string GetCacheKey()
        {
            // 前缀:租户:用户ID:设备类型
            var key = $"{LoginCacheKeyPrefix}{UserContextService.TenantId}:{UserContextService.UserId}:{UserContextService.DeviceType.ToString()}";

            return key;
        }

        /// <summary>
        /// 获取缓存Key
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        private string GetCacheKey(string TenantId, decimal UserId, DeviceTypeEnum DeviceType)
        {
            // 前缀:租户:用户ID:设备类型
            var key = $"{LoginCacheKeyPrefix}{TenantId}:{UserId}:{DeviceType.ToString()}";

            return key;
        }

    }
}
