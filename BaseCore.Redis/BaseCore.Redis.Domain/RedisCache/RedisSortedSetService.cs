using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis SortedSet（有序集合）操作服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisSortedSetService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化SortedSet服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisSortedSetService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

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
                return await _db.SortedSetAddAsync(sortedSetKey, value, score);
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
                return await _db.SortedSetAddAsync(sortedSetKey, sortedEntries);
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
                var values = await _db.SortedSetRangeByScoreAsync(sortedSetKey, startScore, stopScore, order: order);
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
                var values = await _db.SortedSetRangeByRankAsync(sortedSetKey, startRank, stopRank, order: order);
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
                var score = await _db.SortedSetScoreAsync(sortedSetKey, value);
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
                return await _db.SortedSetIncrementAsync(sortedSetKey, value, increment);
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
                return await _db.SortedSetRemoveAsync(sortedSetKey, value);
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
                return await _db.SortedSetLengthAsync(sortedSetKey);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis ZCARD操作失败，SortedSetKey: {SortedSetKey}", sortedSetKey);
                return -1;
            }
        }

        #endregion
    }
}
