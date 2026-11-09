using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis Hash（哈希）操作服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisHashService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化Hash服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisHashService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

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
                return await _db.HashSetAsync(hashKey, field, value);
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
                await _db.HashSetAsync(hashKey, hashEntries);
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
                _db.HashSet(hashKey, hashEntries);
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
                var value = _db.HashGet(hashKey, field);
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
                var value = await _db.HashGetAsync(hashKey, field);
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
                var value = await _db.HashGetFieldAsync<T>(hashKey, field);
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
                var entries = await _db.HashGetAllAsync(hashKey);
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
                return await _db.HashDeleteAsync(hashKey, hashFields);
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
                return await _db.HashExistsAsync(hashKey, field);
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
                return await _db.HashIncrementAsync(hashKey, field, incrementValue);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis HINCRBY操作失败，HashKey: {HashKey}, Field: {Field}", hashKey, field);
                return -1;
            }
        }

        #endregion
    }
}
