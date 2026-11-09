using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 字符串（String）与对象序列化服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例，
    /// 因此库号（dbIndex）与连接完全由 <see cref="RedisService"/> 决定。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisStringService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// 写入 Redis 时用的序列化选项：中文等非 ASCII 字符按 UTF-8 原样写入，
        /// 不再被默认编码器转成 \uXXXX 转义（否则用 redis 客户端看缓存值全是转义序列，像乱码）。
        /// </summary>
        private static readonly JsonSerializerOptions _jsonWriteOptions = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// 初始化字符串服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisStringService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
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
                var redisValue = await _db.StringGetAsync(key);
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
                return await _db.StringSetAsync(key, value);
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
                return _db.StringSet(key, value, TimeSpan.FromSeconds(expirySeconds));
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
                return await _db.StringSetAsync(key, value, TimeSpan.FromSeconds(expirySeconds));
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
                return await _db.StringSetAsync(key, value, expiry, When.NotExists);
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
                return await _db.StringAppendAsync(key, value);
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
                return await _db.StringLengthAsync(key);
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
        /// await strings.SetObjectAsync("user:1", user, 3600);
        /// </code>
        /// </example>
        public async Task<bool> SetObjectAsync<T>(string key, T value, int? expirySeconds = null)
        {
            try
            {
                var json = JsonSerializer.Serialize(value, _jsonWriteOptions);
                if (expirySeconds.HasValue)
                    return await _db.StringSetAsync(key, json, TimeSpan.FromSeconds(expirySeconds.Value));
                return await _db.StringSetAsync(key, json);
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
        /// var user = await strings.GetObjectAsync&lt;User&gt;("user:1");
        /// if (user != null) { /* 处理用户对象 */ }
        /// </code>
        /// </example>
        public async Task<T?> GetObjectAsync<T>(string key)
        {
            try
            {
                var json = await _db.StringGetAsync(key);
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
        /// var user = strings.GetObject&lt;User&gt;("user:1");
        /// if (user != null) { /* 处理用户对象 */ }
        /// </code>
        /// </example>
        public T? GetObject<T>(string key)
        {
            try
            {
                var json = _db.StringGet(key);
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
    }
}
