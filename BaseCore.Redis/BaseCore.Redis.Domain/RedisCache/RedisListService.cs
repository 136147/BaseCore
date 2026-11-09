using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis List（列表）操作服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisListService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化List服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisListService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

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
                return await _db.ListLeftPushAsync(listKey, value);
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
                return await _db.ListRightPushAsync(listKey, value);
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
                var value = await _db.ListLeftPopAsync(listKey);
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
                var value = await _db.ListRightPopAsync(listKey);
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
                var values = await _db.ListRangeAsync(listKey, start, stop);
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
                return await _db.ListLengthAsync(listKey);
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
                await _db.ListTrimAsync(listKey, start, stop);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis LTRIM操作失败，ListKey: {ListKey}, Start: {Start}, Stop: {Stop}", listKey, start, stop);
            }
        }

        #endregion
    }
}
