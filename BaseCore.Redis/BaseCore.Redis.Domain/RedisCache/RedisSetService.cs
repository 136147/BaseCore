using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis Set（无序集合）操作服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisSetService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化Set服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisSetService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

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
                return await _db.SetAddAsync(setKey, value);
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
                return await _db.SetAddAsync(setKey, redisValues);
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
                var values = await _db.SetMembersAsync(setKey);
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
                return await _db.SetContainsAsync(setKey, value);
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
                return await _db.SetRemoveAsync(setKey, value);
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
                return await _db.SetLengthAsync(setKey);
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
                var value = await _db.SetRandomMemberAsync(setKey);
                return value.IsNull ? null : value.ToString();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SRANDMEMBER操作失败，SetKey: {SetKey}", setKey);
                return null;
            }
        }

        #endregion
    }
}
