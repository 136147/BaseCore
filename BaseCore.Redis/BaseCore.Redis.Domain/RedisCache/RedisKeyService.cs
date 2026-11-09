using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 键管理（存在性/删除/过期/扫描/重命名）与数值计数器服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例，
    /// 键扫描（KEYS）需要 <see cref="IConnectionMultiplexer"/> 获取服务器端句柄。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisKeyService
    {
        private readonly IDatabase _db;
        private readonly IConnectionMultiplexer _connectionMultiplexer;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化键管理服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="connectionMultiplexer">与 <see cref="RedisService"/> 相同的连接复用器（用于键扫描）</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisKeyService(IDatabase db, IConnectionMultiplexer connectionMultiplexer, ILogger<RedisService> logger)
        {
            _db = db;
            _connectionMultiplexer = connectionMultiplexer;
            _logger = logger;
        }

        #region 键管理操作

        /// <summary>
        /// 检查键是否存在
        /// </summary>
        /// <param name="key">要检查的键名</param>
        /// <returns>如果键存在返回true，否则返回false</returns>
        public bool KeyExists(string key)
        {
            try
            {
                return _db.KeyExists(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis EXISTS操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 检查键是否存在
        /// </summary>
        /// <param name="key">要检查的键名</param>
        /// <returns>如果键存在返回true，否则返回false</returns>
        public async Task<bool> KeyExistsAsync(string key)
        {
            try
            {
                return await _db.KeyExistsAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis EXISTS操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 删除指定键
        /// </summary>
        /// <param name="key">要删除的键名</param>
        /// <returns>如果删除成功返回true，如果键不存在返回false</returns>
        public async Task<bool> DeleteKeyAsync(string key)
        {
            try
            {
                return await _db.KeyDeleteAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis DEL操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 获取指定键的剩余过期时间
        /// </summary>
        /// <param name="key">要查询的键名</param>
        /// <returns>
        /// 返回剩余过期时间（TimeSpan），可能的值：
        /// - null: 键不存在
        /// - TimeSpan.MaxValue: 键存在但没有设置过期时间
        /// - 其他: 具体的剩余时间
        /// </returns>
        public async Task<TimeSpan?> GetKeyTTLAsync(string key)
        {
            try
            {
                return await _db.KeyTimeToLiveAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis TTL操作失败，Key: {Key}", key);
                return null;
            }
        }

        /// <summary>
        /// 设置键的过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，如果键不存在返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public bool SetKeyExpiry(string key, int expirySeconds)
        {
            if (expirySeconds <= 0)
                throw new ArgumentException("过期时间必须大于0", nameof(expirySeconds));

            try
            {
                return _db.KeyExpire(key, TimeSpan.FromSeconds(expirySeconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis EXPIRE操作失败，Key: {Key}, Expiry: {Expiry}", key, expirySeconds);
                return false;
            }
        }

        /// <summary>
        /// 设置键的过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，如果键不存在返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public async Task<bool> SetKeyExpiryAsync(string key, int expirySeconds)
        {
            if (expirySeconds <= 0)
                throw new ArgumentException("过期时间必须大于0", nameof(expirySeconds));

            try
            {
                return await _db.KeyExpireAsync(key, TimeSpan.FromSeconds(expirySeconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis EXPIRE操作失败，Key: {Key}, Expiry: {Expiry}", key, expirySeconds);
                return false;
            }
        }

        /// <summary>
        /// 移除键的过期时间，使其永不过期
        /// </summary>
        /// <param name="key">要移除过期时间的键名</param>
        /// <returns>如果移除成功返回true，如果键不存在或没有过期时间返回false</returns>
        public async Task<bool> RemoveKeyExpiryAsync(string key)
        {
            try
            {
                return await _db.KeyPersistAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PERSIST操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 重命名键
        /// </summary>
        /// <param name="oldKey">原键名</param>
        /// <param name="newKey">新键名</param>
        /// <returns>如果重命名成功返回true，否则返回false</returns>
        public async Task<bool> RenameKeyAsync(string oldKey, string newKey)
        {
            try
            {
                await _db.KeyRenameAsync(oldKey, newKey);
                return true;
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis RENAME操作失败，OldKey: {OldKey}, NewKey: {NewKey}", oldKey, newKey);
                return false;
            }
        }

        /// <summary>
        /// 获取匹配指定模式的键列表
        /// </summary>
        /// <param name="pattern">匹配模式，支持通配符 *（任意字符）和 ?（单个字符）</param>
        /// <returns>返回匹配的键名列表</returns>
        /// <example>
        /// <code>
        /// // 获取所有以"user:"开头的键
        /// var keys = await keys.GetKeysAsync("user:*");
        /// </code>
        /// </example>
        /// <remarks>注意：在生产环境中慎用，keys命令可能会阻塞Redis</remarks>
        public async Task<string[]> GetKeysAsync(string pattern)
        {
            try
            {
                var endpoints = _connectionMultiplexer.GetEndPoints();
                var server = _connectionMultiplexer.GetServer(endpoints.First());
                var keys = server.Keys(pattern: pattern).Select(k => k.ToString()).ToArray();
                return await Task.FromResult(keys);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis KEYS操作失败，Pattern: {Pattern}", pattern);
                return Array.Empty<string>();
            }
        }

        #endregion

        #region 数值操作（计数器）

        /// <summary>
        /// 将键对应的数值增加1（如果键不存在则从0开始）
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <returns>返回递增后的值</returns>
        public async Task<long> IncrementAsync(string key)
        {
            try
            {
                return await _db.StringIncrementAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis INCR操作失败，Key: {Key}", key);
                return -1;
            }
        }

        /// <summary>
        /// 将键对应的数值增加指定的步长
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <param name="incrementValue">增加的步长值</param>
        /// <returns>返回递增后的值</returns>
        public async Task<long> IncrementByAsync(string key, long incrementValue)
        {
            try
            {
                return await _db.StringIncrementAsync(key, incrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis INCRBY操作失败，Key: {Key}, Value: {Value}", key, incrementValue);
                return -1;
            }
        }

        /// <summary>
        /// 将键对应的浮点数值增加指定的步长
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <param name="incrementValue">增加的步长值（浮点数）</param>
        /// <returns>返回递增后的值</returns>
        public async Task<double> IncrementByFloatAsync(string key, double incrementValue)
        {
            try
            {
                return await _db.StringIncrementAsync(key, incrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis INCRBYFLOAT操作失败，Key: {Key}, Value: {Value}", key, incrementValue);
                return -1;
            }
        }

        /// <summary>
        /// 将键对应的数值减少1
        /// </summary>
        /// <param name="key">要递减的键名</param>
        /// <returns>返回递减后的值</returns>
        public async Task<long> DecrementAsync(string key)
        {
            try
            {
                return await _db.StringDecrementAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis DECR操作失败，Key: {Key}", key);
                return -1;
            }
        }

        /// <summary>
        /// 将键对应的数值减少指定的步长
        /// </summary>
        /// <param name="key">要递减的键名</param>
        /// <param name="decrementValue">减少的步长值</param>
        /// <returns>返回递减后的值</returns>
        public async Task<long> DecrementByAsync(string key, long decrementValue)
        {
            try
            {
                return await _db.StringDecrementAsync(key, decrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis DECRBY操作失败，Key: {Key}, Value: {Value}", key, decrementValue);
                return -1;
            }
        }

        #endregion
    }
}
