using Furion;
using Furion.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System;
using System.Collections.Generic;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis缓存服务，提供常用的Redis操作方法
    /// </summary>
    /// <remarks>
    /// 使用示例：
    /// <code>
    /// public class UserService
    /// {
    ///     private readonly RedisService _redisService;
    ///     
    ///     public UserService(RedisService redisService)
    ///     {
    ///         _redisService = redisService;
    ///     }
    /// }
    /// </code>
    /// </remarks>
    public class RedisService : IScoped
    {
        private readonly ILogger<RedisService> _logger;
        private readonly IConnectionMultiplexer _connectionMultiplexer;
        private readonly int _dbIndex;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// 获取Redis数据库操作实例，用于执行原生Redis命令
        /// </summary>
        /// <remarks>
        /// 当封装的方法不满足需求时，可以直接使用此属性调用StackExchange.Redis的所有原生方法
        /// </remarks>
        public IDatabase RedisDb { get; private set; }

        /// <summary>
        /// 获取Redis服务器信息
        /// </summary>
        public IServer Server { get; private set; }

        /// <summary>
        /// 初始化Redis服务实例
        /// </summary>
        /// <param name="dbIndex">数据库索引，默认使用0号数据库，传入-1或null时使用默认值0</param>
        /// <exception cref="InvalidOperationException">当Redis连接未注册时抛出</exception>
        public RedisService(int dbIndex = -1)
        {
            _connectionMultiplexer = App.GetService<IConnectionMultiplexer>()
                ?? throw new InvalidOperationException("Redis连接未注册，请在Startup中注册Redis服务");

            _dbIndex = dbIndex >= 0 ? dbIndex : 0;
            RedisDb = _connectionMultiplexer.GetDatabase(_dbIndex);
            Server = _connectionMultiplexer.GetServer(_connectionMultiplexer.GetEndPoints().First());
            _logger = App.GetService<ILogger<RedisService>>();
        }

        #region 基础键值对操作 (String类型)

        /// <summary>
        /// 获取指定键的字符串值
        /// </summary>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回键对应的字符串值，如果键不存在则返回null</returns>
        public async Task<string?> GetStringAsync(string key)
        {
            try
            {
                var redisValue = await RedisDb.StringGetAsync(key);
                return redisValue.IsNull ? null : redisValue.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis GET操作失败，Key: {Key}", key);
                return null;
            }
        }

        /// <summary>
        /// 设置键值对（永不过期）
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        public async Task<bool> SetStringAsync(string key, string value)
        {
            try
            {
                return await RedisDb.StringSetAsync(key, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SET操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 设置键值对并指定过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public bool SetTTL(string key, string value, int expirySeconds, bool keepTtl = true)
        {
            if (expirySeconds <= 0)
                throw new ArgumentException("过期时间必须大于0", nameof(expirySeconds));

            try
            {
                return RedisDb.StringSet(key, value, TimeSpan.FromSeconds(expirySeconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SETEX操作失败，Key: {Key}, Expiry: {Expiry}", key, expirySeconds);
                return false;
            }
        }

        /// <summary>
        /// 设置键值对并指定过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public async Task<bool> SetTTLAsync(string key, string value, int expirySeconds, bool keepTtl = true)
        {
            if (expirySeconds <= 0)
                throw new ArgumentException("过期时间必须大于0", nameof(expirySeconds));

            try
            {
                return await RedisDb.StringSetAsync(key, value, TimeSpan.FromSeconds(expirySeconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SETEX操作失败，Key: {Key}, Expiry: {Expiry}", key, expirySeconds);
                return false;
            }
        }

        /// <summary>
        /// 设置键值对（仅在键不存在时）
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">可选的过期时间（秒）</param>
        /// <returns>如果设置成功返回true（键不存在），如果键已存在返回false</returns>
        public async Task<bool> SetIfNotExistsAsync(string key, string value, int? expirySeconds = null)
        {
            try
            {
                var expiry = expirySeconds.HasValue ? TimeSpan.FromSeconds(expirySeconds.Value) : (TimeSpan?)null;
                return await RedisDb.StringSetAsync(key, value, expiry, When.NotExists);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SETNX操作失败，Key: {Key}", key);
                return false;
            }
        }

        /// <summary>
        /// 为键追加字符串值
        /// </summary>
        /// <param name="key">要追加的键名</param>
        /// <param name="value">要追加的字符串</param>
        /// <returns>返回追加后字符串的长度</returns>
        public async Task<long> AppendStringAsync(string key, string value)
        {
            try
            {
                return await RedisDb.StringAppendAsync(key, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis APPEND操作失败，Key: {Key}", key);
                return -1;
            }
        }

        /// <summary>
        /// 获取字符串值的长度
        /// </summary>
        /// <param name="key">要查询的键名</param>
        /// <returns>返回字符串的长度，如果键不存在返回0</returns>
        public async Task<long> GetStringLengthAsync(string key)
        {
            try
            {
                return await RedisDb.StringLengthAsync(key);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis STRLEN操作失败，Key: {Key}", key);
                return -1;
            }
        }


        #endregion

        #region 对象序列化操作

        /// <summary>
        /// 存储对象（自动JSON序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">存储的键名</param>
        /// <param name="value">要存储的对象</param>
        /// <param name="expirySeconds">可选的过期时间（秒），不指定则永不过期</param>
        /// <returns>如果存储成功返回true，否则返回false</returns>
        /// <example>
        /// <code>
        /// var user = new User { Id = 1, Name = "张三" };
        /// await _redisService.SetObjectAsync("user:1", user, 3600);
        /// </code>
        /// </example>
        public async Task<bool> SetObjectAsync<T>(string key, T value, int? expirySeconds = null)
        {
            try
            {
                var json = JsonSerializer.Serialize(value);
                if (expirySeconds.HasValue)
                    return await RedisDb.StringSetAsync(key, json, TimeSpan.FromSeconds(expirySeconds.Value));
                return await RedisDb.StringSetAsync(key, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis对象序列化存储失败，Key: {Key}, Type: {Type}", key, typeof(T).Name);
                return false;
            }
        }

        /// <summary>
        /// 获取对象（自动JSON反序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回反序列化的对象，如果键不存在或反序列化失败则返回default(T)</returns>
        /// <example>
        /// <code>
        /// var user = await _redisService.GetObjectAsync&lt;User&gt;("user:1");
        /// if (user != null) { /* 处理用户对象 */ }
        /// </code>
        /// </example>
        public async Task<T?> GetObjectAsync<T>(string key)
        {
            try
            {
                var json = await RedisDb.StringGetAsync(key);
                if (json.IsNull)
                    return default;

                return JsonSerializer.Deserialize<T>(json.ToString(), _jsonOptions);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis对象反序列化失败，Key: {Key}, Type: {Type}", key, typeof(T).Name);
                return default;
            }
        }

        /// <summary>
        /// 获取对象（自动JSON反序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回反序列化的对象，如果键不存在或反序列化失败则返回default(T)</returns>
        /// <example>
        /// <code>
        /// var user = await _redisService.GetObjectAsync&lt;User&gt;("user:1");
        /// if (user != null) { /* 处理用户对象 */ }
        /// </code>
        /// </example>
        public T? GetObject<T>(string key)
        {
            try
            {
                var json = RedisDb.StringGet(key);
                if (json.IsNull)
                    return default;

                return JsonSerializer.Deserialize<T>(json.ToString(), _jsonOptions);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis对象反序列化失败，Key: {Key}, Type: {Type}", key, typeof(T).Name);
                return default;
            }
        }

        #endregion

        #region 批量操作

        /// <summary>
        /// 批量获取多个键的字符串值
        /// </summary>
        /// <param name="keys">要获取的键名数组</param>
        /// <returns>返回与键顺序对应的字符串数组，不存在的键对应null</returns>
        /// <example>
        /// <code>
        /// var values = await _redisService.GetStringsAsync("user:1", "user:2", "user:3");
        /// // values[0] 对应 "user:1"，不存在的键返回null
        /// </code>
        /// </example>
        public async Task<string?[]> GetStringsAsync(params string[] keys)
        {
            if (keys == null || keys.Length == 0)
                return Array.Empty<string>();

            try
            {
                var redisKeys = keys.Select(k => (RedisKey)k).ToArray();
                var redisValues = await RedisDb.StringGetAsync(redisKeys);
                return redisValues.Select(v => v.IsNull ? null : v.ToString()).ToArray();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis批量GET操作失败，Keys: {Keys}", string.Join(",", keys));
                return keys.Select(_ => (string?)null).ToArray();
            }
        }

        /// <summary>
        /// 批量设置多个键值对
        /// </summary>
        /// <param name="keyValues">键值对字典</param>
        /// <returns>如果所有键都设置成功返回true，否则返回false</returns>
        public async Task<bool> SetStringsAsync(Dictionary<string, string> keyValues)
        {
            if (keyValues == null || keyValues.Count == 0)
                return true;

            try
            {
                var entries = keyValues.Select(kv => new KeyValuePair<RedisKey, RedisValue>(kv.Key, kv.Value)).ToArray();
                return await RedisDb.StringSetAsync(entries);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis批量SET操作失败，Count: {Count}", keyValues.Count);
                return false;
            }
        }

        /// <summary>
        /// 批量删除多个键
        /// </summary>
        /// <param name="keys">要删除的键名数组</param>
        /// <returns>返回成功删除的键数量</returns>
        public async Task<long> DeleteKeysAsync(params string[] keys)
        {
            if (keys == null || keys.Length == 0)
                return 0;

            try
            {
                var redisKeys = keys.Select(k => (RedisKey)k).ToArray();
                return await RedisDb.KeyDeleteAsync(redisKeys);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis批量DELETE操作失败，Keys: {Keys}", string.Join(",", keys));
                return 0;
            }
        }

        #endregion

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
                return RedisDb.KeyExists(key);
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
                return await RedisDb.KeyExistsAsync(key);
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
                return await RedisDb.KeyDeleteAsync(key);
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
                return await RedisDb.KeyTimeToLiveAsync(key);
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
                return RedisDb.KeyExpire(key, TimeSpan.FromSeconds(expirySeconds));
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
                return await RedisDb.KeyExpireAsync(key, TimeSpan.FromSeconds(expirySeconds));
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
                return await RedisDb.KeyPersistAsync(key);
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
                await RedisDb.KeyRenameAsync(oldKey, newKey);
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
        /// var keys = await _redisService.GetKeysAsync("user:*");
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
                return await RedisDb.StringIncrementAsync(key);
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
                return await RedisDb.StringIncrementAsync(key, incrementValue);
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
                return await RedisDb.StringIncrementAsync(key, incrementValue);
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
                return await RedisDb.StringDecrementAsync(key);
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
                return await RedisDb.StringDecrementAsync(key, decrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis DECRBY操作失败，Key: {Key}, Value: {Value}", key, decrementValue);
                return -1;
            }
        }

        #endregion

        #region Hash操作

        /// <summary>
        /// 设置Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <param name="value">字段值</param>
        /// <returns>如果是新字段返回true，更新现有字段返回false</returns>
        public async Task<bool> HashSetAsync(string hashKey, string field, string value)
        {
            try
            {
                return await RedisDb.HashSetAsync(hashKey, field, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HSET操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return false;
            }
        }

        /// <summary>
        /// 批量设置Hash字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="entries">字段和值的键值对</param>
        public async Task HashSetBatchAsync(string hashKey, Dictionary<string, string> entries)
        {
            if (entries == null || entries.Count == 0)
                return;

            try
            {
                var hashEntries = entries.Select(kv => new HashEntry(kv.Key, kv.Value)).ToArray();
                await RedisDb.HashSetAsync(hashKey, hashEntries);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HMSET操作失败，HashKey: {HashKey}, Count: {Count}", hashKey, entries.Count);
            }
        }

        /// <summary>
        /// 批量设置Hash字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="entries">字段和值的键值对</param>
        public bool HashSetBatch(string hashKey, Dictionary<string, string> entries)
        {
            if (entries == null || entries.Count == 0)
                return false;

            try
            {
                var hashEntries = entries.Select(kv => new HashEntry(kv.Key, kv.Value)).ToArray();
                RedisDb.HashSet(hashKey, hashEntries);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HMSET操作失败，HashKey: {HashKey}, Count: {Count}", hashKey, entries.Count);
            }

            return true;
        }

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public string HashGet(string hashKey, string field)
        {
            var result = string.Empty;
            try
            {
                var value = RedisDb.HashGet(hashKey, field);
                result = value.IsNull ? string.Empty : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HGET操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return result;
            }

            return result;
        }

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public async Task<string> HashGetAsync(string hashKey, string field)
        {
            var result = string.Empty;
            try
            {
                var value = await RedisDb.HashGetAsync(hashKey, field);
                result = value.IsNull ? string.Empty : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HGET操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return result;
            }

            return result;
        }

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public async Task<T> HashGetAsync<T>(string hashKey, string field)
        {
            T result = default!;
            try
            {
                var value = await RedisDb.HashGetFieldAsync<T>(hashKey, field);
                result = value;
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HGET操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return result;
            }

            return result;
        }

        /// <summary>
        /// 获取Hash的所有字段和值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <returns>返回字典，如果Hash不存在返回空字典</returns>
        public async Task<Dictionary<string, string>> HashGetAllAsync(string hashKey)
        {
            try
            {
                var entries = await RedisDb.HashGetAllAsync(hashKey);
                return entries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HGETALL操作失败，HashKey: {HashKey}", hashKey);
                return new Dictionary<string, string>();
            }
        }

        /// <summary>
        /// 删除Hash的一个或多个字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="fields">要删除的字段名数组</param>
        /// <returns>返回成功删除的字段数量</returns>
        public async Task<long> HashDeleteAsync(string hashKey, params string[] fields)
        {
            if (fields == null || fields.Length == 0)
                return 0;

            try
            {
                var hashFields = fields.Select(f => (RedisValue)f).ToArray();
                return await RedisDb.HashDeleteAsync(hashKey, hashFields);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HDEL操作失败，HashKey: {HashKey}, Fields: {Fields}", hashKey, string.Join(",", fields));
                return 0;
            }
        }

        /// <summary>
        /// 判断Hash字段是否存在
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>如果字段存在返回true，否则返回false</returns>
        public async Task<bool> HashExistsAsync(string hashKey, string field)
        {
            try
            {
                return await RedisDb.HashExistsAsync(hashKey, field);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HEXISTS操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return false;
            }
        }

        /// <summary>
        /// 为Hash字段值增加指定数值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <param name="incrementValue">增加的值</param>
        /// <returns>返回增加后的值</returns>
        public async Task<long> HashIncrementAsync(string hashKey, string field, long incrementValue = 1)
        {
            try
            {
                return await RedisDb.HashIncrementAsync(hashKey, field, incrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HINCRBY操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return -1;
            }
        }

        #endregion

        #region List操作

        /// <summary>
        /// 从列表左侧推入元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="value">要推入的值</param>
        /// <returns>返回推入后列表的长度</returns>
        public async Task<long> ListLeftPushAsync(string listKey, string value)
        {
            try
            {
                return await RedisDb.ListLeftPushAsync(listKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LPUSH操作失败，ListKey: {ListKey}", listKey);
                return -1;
            }
        }

        /// <summary>
        /// 从列表右侧推入元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="value">要推入的值</param>
        /// <returns>返回推入后列表的长度</returns>
        public async Task<long> ListRightPushAsync(string listKey, string value)
        {
            try
            {
                return await RedisDb.ListRightPushAsync(listKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis RPUSH操作失败，ListKey: {ListKey}", listKey);
                return -1;
            }
        }

        /// <summary>
        /// 从列表左侧弹出元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回弹出的值，如果列表为空返回null</returns>
        public async Task<string?> ListLeftPopAsync(string listKey)
        {
            try
            {
                var value = await RedisDb.ListLeftPopAsync(listKey);
                return value.IsNull ? null : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LPOP操作失败，ListKey: {ListKey}", listKey);
                return null;
            }
        }

        /// <summary>
        /// 从列表右侧弹出元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回弹出的值，如果列表为空返回null</returns>
        public async Task<string?> ListRightPopAsync(string listKey)
        {
            try
            {
                var value = await RedisDb.ListRightPopAsync(listKey);
                return value.IsNull ? null : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis RPOP操作失败，ListKey: {ListKey}", listKey);
                return null;
            }
        }

        /// <summary>
        /// 获取列表指定范围的元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="start">起始索引（从0开始）</param>
        /// <param name="stop">结束索引（-1表示到列表末尾）</param>
        /// <returns>返回元素列表</returns>
        public async Task<string[]> ListRangeAsync(string listKey, int start = 0, int stop = -1)
        {
            try
            {
                var values = await RedisDb.ListRangeAsync(listKey, start, stop);
                return values.Select(v => v.ToString()).ToArray();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LRANGE操作失败，ListKey: {ListKey}", listKey);
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// 获取列表长度
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回列表长度，如果列表不存在返回0</returns>
        public async Task<long> ListLengthAsync(string listKey)
        {
            try
            {
                return await RedisDb.ListLengthAsync(listKey);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LLEN操作失败，ListKey: {ListKey}", listKey);
                return -1;
            }
        }

        /// <summary>
        /// 修剪列表，只保留指定范围内的元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="start">起始索引</param>
        /// <param name="stop">结束索引</param>
        public async Task ListTrimAsync(string listKey, int start, int stop)
        {
            try
            {
                await RedisDb.ListTrimAsync(listKey, start, stop);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LTRIM操作失败，ListKey: {ListKey}, Start: {Start}, Stop: {Stop}", listKey, start, stop);
            }
        }

        #endregion

        #region Set操作（无序集合）

        /// <summary>
        /// 向集合添加元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要添加的值</param>
        /// <returns>如果是新元素返回true，如果元素已存在返回false</returns>
        public async Task<bool> SetAddAsync(string setKey, string value)
        {
            try
            {
                return await RedisDb.SetAddAsync(setKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SADD操作失败，SetKey: {SetKey}", setKey);
                return false;
            }
        }

        /// <summary>
        /// 批量向集合添加元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="values">要添加的值数组</param>
        /// <returns>返回成功添加的元素数量</returns>
        public async Task<long> SetAddBatchAsync(string setKey, params string[] values)
        {
            if (values == null || values.Length == 0)
                return 0;

            try
            {
                var redisValues = values.Select(v => (RedisValue)v).ToArray();
                return await RedisDb.SetAddAsync(setKey, redisValues);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SADD批量操作失败，SetKey: {SetKey}, Count: {Count}", setKey, values.Length);
                return 0;
            }
        }

        /// <summary>
        /// 获取集合中的所有元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SetMembersAsync(string setKey)
        {
            try
            {
                var values = await RedisDb.SetMembersAsync(setKey);
                return values.Select(v => v.ToString()).ToArray();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SMEMBERS操作失败，SetKey: {SetKey}", setKey);
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// 判断元素是否在集合中
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要检查的值</param>
        /// <returns>如果存在返回true，否则返回false</returns>
        public async Task<bool> SetContainsAsync(string setKey, string value)
        {
            try
            {
                return await RedisDb.SetContainsAsync(setKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SISMEMBER操作失败，SetKey: {SetKey}", setKey);
                return false;
            }
        }

        /// <summary>
        /// 从集合中移除元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要移除的值</param>
        /// <returns>如果移除成功返回true，如果元素不存在返回false</returns>
        public async Task<bool> SetRemoveAsync(string setKey, string value)
        {
            try
            {
                return await RedisDb.SetRemoveAsync(setKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SREM操作失败，SetKey: {SetKey}", setKey);
                return false;
            }
        }

        /// <summary>
        /// 获取集合的元素数量
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回集合的大小</returns>
        public async Task<long> SetLengthAsync(string setKey)
        {
            try
            {
                return await RedisDb.SetLengthAsync(setKey);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SCARD操作失败，SetKey: {SetKey}", setKey);
                return -1;
            }
        }

        /// <summary>
        /// 随机获取集合中的一个元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回随机元素，如果集合为空返回null</returns>
        public async Task<string?> SetRandomMemberAsync(string setKey)
        {
            try
            {
                var value = await RedisDb.SetRandomMemberAsync(setKey);
                return value.IsNull ? null : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SRANDMEMBER操作失败，SetKey: {SetKey}", setKey);
                return null;
            }
        }

        #endregion

        #region Sorted Set操作（有序集合）

        /// <summary>
        /// 向有序集合添加元素（带分数）
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <param name="score">分数（用于排序）</param>
        /// <returns>如果是新元素返回true，更新已有元素返回false</returns>
        public async Task<bool> SortedSetAddAsync(string sortedSetKey, string value, double score)
        {
            try
            {
                return await RedisDb.SortedSetAddAsync(sortedSetKey, value, score);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZADD操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return false;
            }
        }

        /// <summary>
        /// 批量向有序集合添加元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="entries">元素和分数的键值对</param>
        /// <returns>返回成功添加的元素数量</returns>
        public async Task<long> SortedSetAddBatchAsync(string sortedSetKey, Dictionary<string, double> entries)
        {
            if (entries == null || entries.Count == 0)
                return 0;

            try
            {
                var sortedEntries = entries.Select(kv => new SortedSetEntry(kv.Key, kv.Value)).ToArray();
                return await RedisDb.SortedSetAddAsync(sortedSetKey, sortedEntries);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZADD批量操作失败，SortedSetKey: {SortedSetKey}, Count: {Count}", sortedSetKey, entries.Count);
                return 0;
            }
        }

        /// <summary>
        /// 获取有序集合中指定分数范围的元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="startScore">起始分数（包含）</param>
        /// <param name="stopScore">结束分数（包含）</param>
        /// <param name="order">排序方式（默认升序）</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SortedSetRangeByScoreAsync(string sortedSetKey, double startScore, double stopScore, Order order = Order.Ascending)
        {
            try
            {
                var values = await RedisDb.SortedSetRangeByScoreAsync(sortedSetKey, startScore, stopScore, order: order);
                return values.Select(v => v.ToString()).ToArray();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZRANGEBYSCORE操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// 获取有序集合中指定排名范围的元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="startRank">起始排名（从0开始）</param>
        /// <param name="stopRank">结束排名</param>
        /// <param name="order">排序方式（默认升序）</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SortedSetRangeByRankAsync(string sortedSetKey, long startRank, long stopRank, Order order = Order.Ascending)
        {
            try
            {
                var values = await RedisDb.SortedSetRangeByRankAsync(sortedSetKey, startRank, stopRank, order: order);
                return values.Select(v => v.ToString()).ToArray();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZRANGE操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// 获取元素的分数
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <returns>返回分数，如果元素不存在返回null</returns>
        public async Task<double?> SortedSetScoreAsync(string sortedSetKey, string value)
        {
            try
            {
                var score = await RedisDb.SortedSetScoreAsync(sortedSetKey, value);
                return score;
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZSCORE操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return null;
            }
        }

        /// <summary>
        /// 增加元素的分数
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <param name="increment">增加的分数</param>
        /// <returns>返回增加后的分数</returns>
        public async Task<double> SortedSetIncrementAsync(string sortedSetKey, string value, double increment = 1)
        {
            try
            {
                return await RedisDb.SortedSetIncrementAsync(sortedSetKey, value, increment);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZINCRBY操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return -1;
            }
        }

        /// <summary>
        /// 从有序集合中移除元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">要移除的元素值</param>
        /// <returns>如果移除成功返回true，否则返回false</returns>
        public async Task<bool> SortedSetRemoveAsync(string sortedSetKey, string value)
        {
            try
            {
                return await RedisDb.SortedSetRemoveAsync(sortedSetKey, value);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZREM操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return false;
            }
        }

        /// <summary>
        /// 获取有序集合的元素数量
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <returns>返回有序集合的大小</returns>
        public async Task<long> SortedSetLengthAsync(string sortedSetKey)
        {
            try
            {
                return await RedisDb.SortedSetLengthAsync(sortedSetKey);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZCARD操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return -1;
            }
        }

        #endregion

        #region 分布式锁（使用内置方法）

        /// <summary>
        /// 尝试获取分布式锁
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">锁的唯一标识（建议使用GUID）</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒），防止死锁</param>
        /// <returns>如果获取锁成功返回true，否则返回false</returns>
        /// <example>
        /// <code>
        /// var lockKey = "order:123:lock";
        /// var lockValue = Guid.NewGuid().ToString();
        /// if (await _redisService.AcquireLockAsync(lockKey, lockValue, 5000))
        /// {
        ///     try
        ///     {
        ///         // 执行业务逻辑
        ///     }
        ///     finally
        ///     {
        ///         await _redisService.ReleaseLockAsync(lockKey, lockValue);
        ///     }
        /// }
        /// </code>
        /// </example>
        public async Task<bool> AcquireLockAsync(string lockKey, string lockValue, int expiryMilliseconds = 30000)
        {
            try
            {
                return await RedisDb.LockTakeAsync(lockKey, lockValue, TimeSpan.FromMilliseconds(expiryMilliseconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis获取锁失败，LockKey: {LockKey}", lockKey);
                return false;
            }
        }

        /// <summary>
        /// 释放分布式锁（需要匹配锁的值，防止误删其他客户端的锁）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">创建锁时设置的唯一标识</param>
        /// <returns>如果释放成功返回true，否则返回false</returns>
        /// <remarks>
        /// LockReleaseAsync 方法内部保证原子性：只有当key存在且值匹配时才会释放
        /// </remarks>
        public async Task<bool> ReleaseLockAsync(string lockKey, string lockValue)
        {
            try
            {
                return await RedisDb.LockReleaseAsync(lockKey, lockValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis释放锁失败，LockKey: {LockKey}", lockKey);
                return false;
            }
        }

        /// <summary>
        /// 延长分布式锁的过期时间
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">锁的唯一标识</param>
        /// <param name="additionalMilliseconds">延长的毫秒数</param>
        /// <returns>如果延长成功返回true，否则返回false</returns>
        /// <remarks>
        /// 用于长时间操作，防止锁在执行过程中过期
        /// </remarks>
        public async Task<bool> ExtendLockAsync(string lockKey, string lockValue, int additionalMilliseconds = 30000)
        {
            try
            {
                // 先查询当前剩余时间
                var currentLockValue = await RedisDb.LockQueryAsync(lockKey);
                if (currentLockValue != lockValue)
                    return false; // 锁已被其他客户端持有或不存在

                // 延长锁时间（需要重新设置过期时间）
                return await RedisDb.LockExtendAsync(lockKey, lockValue, TimeSpan.FromMilliseconds(additionalMilliseconds));
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis延长锁失败，LockKey: {LockKey}", lockKey);
                return false;
            }
        }

        /// <summary>
        /// 查询锁的当前持有者
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <returns>返回持有者的标识，如果没有锁则返回RedisValue.Null</returns>
        public async Task<string?> QueryLockAsync(string lockKey)
        {
            try
            {
                var value = await RedisDb.LockQueryAsync(lockKey);
                return value.IsNull ? null : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis查询锁失败，LockKey: {LockKey}", lockKey);
                return null;
            }
        }

        /// <summary>
        /// 尝试获取锁并自动释放（推荐使用方式）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒）</param>
        /// <param name="action">获取锁成功后要执行的业务逻辑</param>
        /// <returns>如果成功获取锁并执行了action返回true，否则返回false</returns>
        /// <example>
        /// <code>
        /// await _redisService.TryLockAsync("order:123:lock", 5000, async () =>
        /// {
        ///     // 处理订单业务逻辑
        /// });
        /// </code>
        /// </example>
        public async Task<bool> TryLockAsync(string lockKey, int expiryMilliseconds, Func<Task> action)
        {
            var lockValue = Guid.NewGuid().ToString();
            if (await AcquireLockAsync(lockKey, lockValue, expiryMilliseconds))
            {
                try
                {
                    await action();
                    return true;
                }
                finally
                {
                    await ReleaseLockAsync(lockKey, lockValue);
                }
            }
            return false;
        }

        /// <summary>
        /// 尝试获取锁（带重试机制）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒）</param>
        /// <param name="retryCount">重试次数</param>
        /// <param name="retryDelayMilliseconds">重试间隔（毫秒）</param>
        /// <returns>返回锁的值，如果获取失败返回null</returns>
        public async Task<string?> AcquireLockWithRetryAsync(string lockKey, int expiryMilliseconds = 30000, int retryCount = 3, int retryDelayMilliseconds = 100)
        {
            for (int i = 0; i < retryCount; i++)
            {
                var lockValue = Guid.NewGuid().ToString();
                if (await AcquireLockAsync(lockKey, lockValue, expiryMilliseconds))
                {
                    return lockValue;
                }

                if (i < retryCount - 1)
                {
                    await Task.Delay(retryDelayMilliseconds);
                }
            }

            return null; // 获取锁失败
        }

        /// <summary>
        /// 释放锁（带锁值验证的重载）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">锁的唯一标识</param>
        /// <returns>如果释放成功返回true，否则返回false</returns>
        public async Task<bool> ReleaseLockWithValueAsync(string lockKey, string lockValue)
        {
            // 验证锁是否还是自己的
            var currentValue = await RedisDb.LockQueryAsync(lockKey);
            if (currentValue != lockValue)
            {
                _logger.LogWarning("尝试释放不属于自己的锁，LockKey: {LockKey}, CurrentValue: {CurrentValue}, ExpectedValue: {ExpectedValue}",
                    lockKey, currentValue, lockValue);
                return false;
            }

            return await RedisDb.LockReleaseAsync(lockKey, lockValue);
        }

        #endregion

        #region 发布/订阅

        /// <summary>
        /// 发布消息到频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        /// <example>
        /// <code>
        /// // 方式1：使用字符串
        /// await _redisService.PublishAsync("user:notifications", "新用户注册");
        /// 
        /// // 方式2：使用RedisChannel（支持模式匹配）
        /// var channel = new RedisChannel("user:*", RedisChannel.PatternMode.Pattern);
        /// await _redisService.PublishAsync(channel, "用户事件");
        /// </code>
        /// </example>
        public async Task<long> PublishAsync(RedisChannel channel, string message)
        {
            try
            {
                return await RedisDb.PublishAsync(channel, message);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PUBLISH操作失败，Channel: {Channel}", channel);
                return -1;
            }
        }

        /// <summary>
        /// 发布消息到频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        public async Task<long> PublishAsync(string channel, string message)
        {
            try
            {
                var channelRedis = RedisChannelHelper.Literal(channel);

                return await PublishAsync(channelRedis, message);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PUBLISH操作失败，Channel: {Channel}", channel);
                return -1;
            }
        }

        /// <summary>
        /// 订阅频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="handler">消息处理委托，参数：频道、消息</param>
        /// <returns>订阅者对象，可用于取消订阅</returns>
        /// <example>
        /// <code>
        /// // 订阅单个频道
        /// var subscriber = await _redisService.SubscribeAsync("user:notifications", (channel, message) =>
        /// {
        ///     Console.WriteLine($"收到消息：{message}");
        /// });
        /// 
        /// // 订阅模式匹配频道（需要先启用Redis的psubscribe功能）
        /// var patternChannel = new RedisChannel("user:*", RedisChannel.PatternMode.Pattern);
        /// var patternSubscriber = await _redisService.SubscribeAsync(patternChannel, (channel, message) =>
        /// {
        ///     Console.WriteLine($"模式匹配频道 {channel} 收到消息：{message}");
        /// });
        /// </code>
        /// </example>
        public async Task<IEnumerable<RedisChannel>> SubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.SubscribeAsync(channel, handler);
                return new[] { channel };
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 订阅频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        public async Task SubscribeAsync(string channel, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channelRedis = RedisChannelHelper.Literal(channel);
                await subscriber.SubscribeAsync(channelRedis, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 订阅频道（支持通配符模式）
        /// </summary>
        /// <param name="pattern">匹配模式，如 "user:*" 匹配所有user.开头的频道</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        /// <remarks>
        /// 注意：使用模式订阅需要使用 PSubscribe 命令
        /// </remarks>
        public async Task SubscribePatternAsync(string pattern, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channel = new RedisChannel(pattern, RedisChannel.PatternMode.Pattern);
                await subscriber.SubscribeAsync(channel, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PSUBSCRIBE操作失败，Pattern: {Pattern}", pattern);
                throw;
            }
        }

        /// <summary>
        /// 取消订阅
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">可选：要取消的特定处理委托</param>
        public async Task UnsubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue>? handler = null)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.UnsubscribeAsync(channel, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 取消订阅（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        public async Task UnsubscribeAsync(string channel, Action<RedisChannel, RedisValue>? handler = null)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channelRedis = RedisChannelHelper.Literal(channel);
                await UnsubscribeAsync(channelRedis, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 取消所有订阅
        /// </summary>
        public async Task UnsubscribeAllAsync()
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.UnsubscribeAllAsync();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE ALL操作失败");
                throw;
            }
        }

        /// <summary>
        /// 获取订阅者实例（用于高级订阅操作）
        /// </summary>
        /// <returns>返回ISubscriber实例，可用于批量订阅等高级操作</returns>
        public ISubscriber GetSubscriber()
        {
            return _connectionMultiplexer.GetSubscriber();
        }

        /// <summary>
        /// 创建可等待的订阅者（支持异步枚举）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <returns>返回ChannelMessageQueue，可以用await foreach消费消息</returns>
        /// <example>
        /// <code>
        /// var queue = await _redisService.CreateSubscriberQueueAsync("notifications");
        /// await foreach (var message in queue)
        /// {
        ///     Console.WriteLine($"收到消息：{message.Message}");
        /// }
        /// </code>
        /// </example>
        public async Task<ChannelMessageQueue> CreateSubscriberQueueAsync(string channel)
        {
            var subscriber = _connectionMultiplexer.GetSubscriber();
            var channelRedis = RedisChannelHelper.Literal(channel);

            var queue = await subscriber.SubscribeAsync(channelRedis);
            return queue;
        }

        #endregion

        #region 管道和事务

        /// <summary>
        /// 创建批处理操作（管道）
        /// </summary>
        /// <returns>返回IBatch对象，用于批量执行命令</returns>
        /// <example>
        /// <code>
        /// var batch = _redisService.CreateBatch();
        /// var task1 = batch.StringSetAsync("key1", "value1");
        /// var task2 = batch.StringSetAsync("key2", "value2");
        /// batch.Execute();
        /// await Task.WhenAll(task1, task2);
        /// </code>
        /// </example>
        public IBatch CreateBatch()
        {
            return RedisDb.CreateBatch();
        }

        /// <summary>
        /// 创建事务操作
        /// </summary>
        /// <returns>返回ITransaction对象，用于执行事务命令</returns>
        /// <example>
        /// <code>
        /// var trans = _redisService.CreateTransaction();
        /// trans.AddCondition(Condition.KeyExists("key1"));
        /// var task1 = trans.StringSetAsync("key2", "value2");
        /// var task2 = trans.HashSetAsync("hash1", "field1", "value1");
        /// bool committed = await trans.ExecuteAsync();
        /// if (committed) await Task.WhenAll(task1, task2);
        /// </code>
        /// </example>
        public ITransaction CreateTransaction()
        {
            return RedisDb.CreateTransaction();
        }

        #endregion

        #region 工具方法

        /// <summary>
        /// 生成缓存键（自动添加前缀）
        /// </summary>
        /// <param name="parts">键的各个部分</param>
        /// <returns>返回用冒号连接的缓存键</returns>
        /// <example>
        /// <code>
        /// var key = _redisService.GenerateKey("user", "profile", userId);
        /// // 返回 "user:profile:123"
        /// </code>
        /// </example>
        public static string GenerateKey(params string[] parts)
        {
            return string.Join(":", parts.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>
        /// 清空当前数据库（慎用）
        /// </summary>
        /// <returns>是否清空成功</returns>
        public async Task<bool> FlushDatabaseAsync()
        {
            try
            {
                await Server.FlushDatabaseAsync(_dbIndex);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis FLUSHDB操作失败，DbIndex: {DbIndex}", _dbIndex);
                return false;
            }
        }

        /// <summary>
        /// 获取当前数据库的键数量
        /// </summary>
        /// <returns>返回键的总数</returns>
        public async Task<long> GetDatabaseSizeAsync()
        {
            try
            {
                return await Server.DatabaseSizeAsync(_dbIndex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Redis DBSIZE操作失败，DbIndex: {DbIndex}", _dbIndex);
                return -1;
            }
        }

        #endregion

    }
}
