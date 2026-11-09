using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 分布式锁服务（使用 StackExchange.Redis 内置的 Lock* 方法）
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，使用同一个 <see cref="IDatabase"/> 实例。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisLockService
    {
        private readonly IDatabase _db;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化分布式锁服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisLockService(IDatabase db, ILogger<RedisService> logger)
        {
            _db = db;
            _logger = logger;
        }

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
        /// if (await locks.AcquireLockAsync(lockKey, lockValue, 5000))
        /// {
        ///     try
        ///     {
        ///         // 执行业务逻辑
        ///     }
        ///     finally
        ///     {
        ///         await locks.ReleaseLockAsync(lockKey, lockValue);
        ///     }
        /// }
        /// </code>
        /// </example>
        public async Task<bool> AcquireLockAsync(string lockKey, string lockValue, int expiryMilliseconds = 30000)
        {
            try
            {
                return await _db.LockTakeAsync(lockKey, lockValue, TimeSpan.FromMilliseconds(expiryMilliseconds));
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
                return await _db.LockReleaseAsync(lockKey, lockValue);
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
                var currentLockValue = await _db.LockQueryAsync(lockKey);
                if (currentLockValue != lockValue)
                    return false; // 锁已被其他客户端持有或不存在

                // 延长锁时间（需要重新设置过期时间）
                return await _db.LockExtendAsync(lockKey, lockValue, TimeSpan.FromMilliseconds(additionalMilliseconds));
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
                var value = await _db.LockQueryAsync(lockKey);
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
        /// await locks.TryLockAsync("order:123:lock", 5000, async () =>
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
            var currentValue = await _db.LockQueryAsync(lockKey);
            if (currentValue != lockValue)
            {
                _logger.LogWarning("尝试释放不属于自己的锁，LockKey: {LockKey}, CurrentValue: {CurrentValue}, ExpectedValue: {ExpectedValue}",
                    lockKey, currentValue, lockValue);
                return false;
            }

            return await _db.LockReleaseAsync(lockKey, lockValue);
        }

        #endregion
    }
}
