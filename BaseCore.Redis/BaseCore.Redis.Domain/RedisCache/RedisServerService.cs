using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 服务器级操作服务（清空数据库、统计键数量等）
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IServer"/> 与相同的库号（dbIndex）。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisServerService
    {
        private readonly IServer _server;
        private readonly int _dbIndex;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化服务器级操作服务实例
        /// </summary>
        /// <param name="server">与 <see cref="RedisService"/> 相同的服务器实例</param>
        /// <param name="dbIndex">与 <see cref="RedisService"/> 相同的库号</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisServerService(IServer server, int dbIndex, ILogger<RedisService> logger)
        {
            _server = server;
            _dbIndex = dbIndex;
            _logger = logger;
        }

        /// <summary>
        /// 当前服务使用的 Redis 库号
        /// </summary>
        public int DbIndex => _dbIndex;

        #region 工具方法

        /// <summary>
        /// 清空当前数据库（慎用）
        /// </summary>
        /// <returns>是否清空成功</returns>
        public async Task<bool> FlushDatabaseAsync()
        {
            try
            {
                await _server.FlushDatabaseAsync(_dbIndex);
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
                return await _server.DatabaseSizeAsync(_dbIndex);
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
