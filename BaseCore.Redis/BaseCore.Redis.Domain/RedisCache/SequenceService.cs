using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Redis.Domain
{
    /// <summary>
    /// 分布式锁
    /// </summary>
    public class SequenceService : RedisService
    {
        private static int dbIndex = App.GetConfig<int>("Redis:DlsDb");

        public SequenceService() : base(AppSettingsConfigHelper.DlsDb)
        {

        }

        /// <summary>
        /// Lua 脚本：原子执行 INCRBY + 首次设 EXPIRE
        /// KEYS[1]=RedisKey, ARGV[1]=count, ARGV[2]=ttlSeconds
        /// </summary>
        private const string IncrWithExpireLua = @"
            local current = redis.call('INCRBY', KEYS[1], ARGV[1])
            if current == tonumber(ARGV[1]) then
                redis.call('EXPIRE', KEYS[1], ARGV[2])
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
    }
}
