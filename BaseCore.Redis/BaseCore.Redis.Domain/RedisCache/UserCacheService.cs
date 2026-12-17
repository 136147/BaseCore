using Furion;
using Furion.DependencyInjection;
using Furion.JsonSerialization;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Redis
{
    /// <summary>
    /// 分布式锁
    /// </summary>
    public class UserCacheService : RedisService
    {
        public const string UserMenuCacheKey = "Menu:UserMenuCache";

        public const string MenuCacheKey = "Menu:MenuCache";

        public const string MenuConfigCacheKey = "Menu:MenuConfigCache";

        public const string RolePermissionCacheKey = "Permission:RolePermissionCache";

        public const string UserPermissionCacheKey = "Permission:UserPermissionCache";

        public UserCacheService() : base(AppSettingsConfigHelper.UserDb)
        {

        }

        #region 菜单缓存

        /// <summary>
        /// 设置菜单缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="menuId"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public async Task<bool> SetMenuCache(string tenantId, decimal menuId, object value)
        {
            var key = AppKeyScope.Scope($"{MenuCacheKey}:{tenantId}:{menuId}");

            var json = JSON.Serialize(value);

            await SetTTLAsync(key, json, AppSettingsConfigHelper.UserDbTime * 60, true);

            return true;
        }

        /// <summary>
        /// 获取菜单缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="menuId"></param>
        /// <returns></returns>
        public async Task<T?> GetMenuCache<T>(string tenantId, decimal menuId)
        {
            var key = AppKeyScope.Scope($"{MenuCacheKey}:{tenantId}:{menuId}");

            var res = await GetObjectAsync<T>(key);

            return res;
        }

        #endregion

        #region 菜单项缓存

        /// <summary>
        /// 设置菜单项缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public async Task<bool> SetMenuConfigCache(string tenantId, decimal menuId, object value)
        {
            var key = AppKeyScope.Scope($"{MenuConfigCacheKey}:{tenantId}:{menuId}");

            var json = JSON.Serialize(value);

            await SetTTLAsync(key, json, AppSettingsConfigHelper.UserDbTime * 60, true);

            return true;
        }

        /// <summary>
        /// 获取菜单项缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <returns></returns>
        public async Task<T?> GetMenuConfigCache<T>(string tenantId, decimal menuId)
        {
            var key = AppKeyScope.Scope($"{MenuConfigCacheKey}:{tenantId}:{menuId}");

            var res = await GetObjectAsync<T>(key);

            return res;
        }

        #endregion

        #region 用户-菜单项缓存

        /// <summary>
        /// 设置用户-菜单项缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public async Task<bool> SetUserMenuCache(string tenantId, string userId, object value)
        {
            var key = AppKeyScope.Scope($"{UserMenuCacheKey}:{tenantId}:{userId}");

            var json = JSON.Serialize(value);

            await SetTTLAsync(key, json, AppSettingsConfigHelper.UserDbTime * 60, true);

            return true;
        }

        /// <summary>
        /// 获取用户-菜单项缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <returns></returns>
        public async Task<T?> GetUserMenuCache<T>(string tenantId, string userId)
        {
            var key = AppKeyScope.Scope($"{UserMenuCacheKey}:{tenantId}:{userId}");

            var res = await GetObjectAsync<T>(key);

            return res;
        }

        #endregion

        #region 权限缓存

        /// <summary>
        /// 设置角色菜单缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="roleId"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public async Task<bool> SetRolePermisionCache(string tenantId, decimal roleId, object value)
        {
            var key = AppKeyScope.Scope($"{RolePermissionCacheKey}:{tenantId}:{roleId}");

            var json = JSON.Serialize(value);

            await SetTTLAsync(key, json, AppSettingsConfigHelper.UserDbTime * 60, true);

            return true;
        }

        /// <summary>
        /// 获取角色权限缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="roleId"></param>
        /// <returns></returns>
        public async Task<T?> GetRolePermisionCache<T>(string tenantId, decimal roleId)
        {
            var key = AppKeyScope.Scope($"{RolePermissionCacheKey}:{tenantId}:{roleId}");

            var res = await GetObjectAsync<T>(key);

            return res;
        }

        /// <summary>
        /// 设置用户权限缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public async Task<bool> SetUserPermisionCache(string tenantId, decimal userId, object value)
        {
            var key = AppKeyScope.Scope($"{UserPermissionCacheKey}:{tenantId}:{userId}");

            var json = JSON.Serialize(value);

            await SetTTLAsync(key, json, AppSettingsConfigHelper.UserDbTime * 60, true);

            return true;
        }

        /// <summary>
        /// 获取用户权限缓存
        /// </summary>
        /// <param name="tenantId"></param>
        /// <param name="userId"></param>
        /// <returns></returns>
        public async Task<T?> GetUserPermisionCache<T>(string tenantId, decimal userId)
        {
            var key = AppKeyScope.Scope($"{UserPermissionCacheKey}:{tenantId}:{userId}");

            var res = await GetObjectAsync<T>(key);

            return res;
        }

        #endregion

    }
}
