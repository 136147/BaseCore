using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 批量操作（批量 set/get/delete）与管道（PIPELINE）、事务（TRANSACTION）服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisBatchService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化批量操作服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisBatchService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

        #region 批量操作

        /// <summary>
        /// 批量获取多个键的字符串值
        /// </summary>
        /// <param name="keys">要获取的键名数组</param>
        /// <returns>返回与键顺序对应的字符串数组，不存在的键对应null</returns>
        /// <example>
        /// <code>
        /// var values = await batch.GetStringsAsync("user:1", "user:2", "user:3");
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
                var redisValues = await _db.StringGetAsync(redisKeys);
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
                return await _db.StringSetAsync(entries);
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
                return await _db.KeyDeleteAsync(redisKeys);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis批量DELETE操作失败，Keys: {Keys}", string.Join(",", keys));
                return 0;
            }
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
            return _db.CreateBatch();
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
            return _db.CreateTransaction();
        }

        #endregion
    }
}
