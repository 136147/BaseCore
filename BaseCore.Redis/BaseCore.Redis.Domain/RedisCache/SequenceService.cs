using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Redis.Domain
{
    /// <summary>
    /// 流水号序列服务
    /// </summary>
    public class SequenceService : RedisService
    {
        /// <summary>
        /// 流水号使用独立的 Redis 库（Redis:SequenceDb，默认 4），
        /// 不要复用分布式锁的 DlsDb，否则序列键会和锁键混在同一个库里，清理/迁移时会互相影响。
        /// </summary>
        public SequenceService() : base(AppSettingsConfigHelper.SequenceDb)
        {

        }

        /// <summary>
        /// Lua 脚本：原子执行 INCRBY + 首次设 EXPIRE
        /// KEYS[1]=RedisKey, ARGV[1]=count, ARGV[2]=ttlSeconds
        /// <para>
        /// 注意：<c>ttlSeconds</c> 为 0 表示“永不重置”（<c>ResetTypeEnum.None</c>），
        /// 这时 <b>绝不能</b> 调用 <c>EXPIRE key 0</c>——Redis 里 EXPIRE 传 0 等于立刻删键，
        /// 序列号会被打回 1，每次生成都拿到同一个号码（真实踩过的缺陷）。
        /// 另外只在键还没有 TTL（TTL &lt; 0）时补设，避免每条请求都续期导致序列永不过期。
        /// </para>
        /// </summary>
        private const string IncrWithExpireLua = @"
            local current = redis.call('INCRBY', KEYS[1], ARGV[1])
            local ttl = tonumber(ARGV[2])
            if ttl and ttl > 0 and redis.call('TTL', KEYS[1]) < 0 then
                redis.call('EXPIRE', KEYS[1], ttl)
            end
            return current
        ";

        /// <summary>
        /// 原子执行 INCRBY + 首次设 EXPIRE
        /// </summary>
        /// <param name="key"></param>
        /// <param name="count"></param>
        /// <param name="ttlSeconds"></param>
        /// <returns></returns>
        public async Task<long> IncrWithExpireAsync(string key, int count, int ttlSeconds)
        {
            var redisKey = new RedisKey(key);
            var result = (long)await RedisDb.ScriptEvaluateAsync(
                IncrWithExpireLua,
                new RedisKey[] { redisKey },
                new RedisValue[] { count, ttlSeconds });
            return result;
        }

        /// <summary>
        /// Lua 脚本：用种子值垫底后再原子 INCRBY。
        /// <para>
        /// 用途：Redis 键被人删掉（或换了 Redis 实例）时，序列不能从 1 重新开始，
        /// 而是先把 <c>ARGV[3]</c> 这个“数据库里已知的最大序号”作为种子写回去，再自增。
        /// 只在种子大于当前值时才写，因此正常运行时就是一次普通 INCRBY；
        /// 读取、比较、写入全在脚本内完成，并发下不会出现两个请求同时按旧值垫底。
        /// </para>
        /// KEYS[1]=RedisKey, ARGV[1]=count, ARGV[2]=ttlSeconds, ARGV[3]=seed
        /// </summary>
        private const string IncrWithSeedAndExpireLua = @"
            local current = tonumber(redis.call('GET', KEYS[1]) or '0') or 0
            local seed = tonumber(ARGV[3]) or 0
            if seed > current then
                redis.call('SET', KEYS[1], seed)
                current = seed
            end
            local nextValue = redis.call('INCRBY', KEYS[1], ARGV[1])
            local ttl = tonumber(ARGV[2])
            if ttl and ttl > 0 and redis.call('TTL', KEYS[1]) < 0 then
                redis.call('EXPIRE', KEYS[1], ttl)
            end
            return nextValue
        ";

        /// <summary>
        /// 原子执行「按种子垫底 + INCRBY + 首次设 EXPIRE」
        /// </summary>
        /// <param name="key">序列键</param>
        /// <param name="count">本次占用多少个号</param>
        /// <param name="ttlSeconds">过期秒数，0 表示不过期</param>
        /// <param name="seed">种子值（数据库里已知的最大裸序号），小于等于当前值时不生效</param>
        /// <returns>自增后的裸序号</returns>
        public async Task<long> IncrWithSeedAndExpireAsync(string key, int count, int ttlSeconds, long seed)
        {
            var redisKey = new RedisKey(key);
            var result = (long)await RedisDb.ScriptEvaluateAsync(
                IncrWithSeedAndExpireLua,
                new RedisKey[] { redisKey },
                new RedisValue[] { count, ttlSeconds, seed });
            return result;
        }
    }
}
