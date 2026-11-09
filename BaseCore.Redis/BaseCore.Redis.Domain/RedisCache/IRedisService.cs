using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    public interface IRedisService
    {
        IDatabase RedisDb { get; }

        IServer Server { get; }

        Task<string?> GetStringAsync(string key);

        Task<bool> SetStringAsync(string key, string value);

        bool SetTTL(string key, string value, int expirySeconds, bool keepTtl = true);

        Task<bool> SetTTLAsync(string key, string value, int expirySeconds, bool keepTtl = true);

        Task<bool> SetIfNotExistsAsync(string key, string value, int? expirySeconds = null);

        Task<long> AppendStringAsync(string key, string value);

        Task<long> GetStringLengthAsync(string key);

        Task<bool> SetObjectAsync<T>(string key, T value, int? expirySeconds = null);

        Task<T?> GetObjectAsync<T>(string key);

        T? GetObject<T>(string key);

        Task<string?[]> GetStringsAsync(params string[] keys);

        Task<bool> SetStringsAsync(Dictionary<string, string> keyValues);

        Task<long> DeleteKeysAsync(params string[] keys);

        bool KeyExists(string key);

        Task<bool> KeyExistsAsync(string key);

        Task<bool> DeleteKeyAsync(string key);

        Task<TimeSpan?> GetKeyTTLAsync(string key);

        bool SetKeyExpiry(string key, int expirySeconds);

        Task<bool> SetKeyExpiryAsync(string key, int expirySeconds);

        Task<bool> RemoveKeyExpiryAsync(string key);

        Task<bool> RenameKeyAsync(string oldKey, string newKey);

        Task<string[]> GetKeysAsync(string pattern);

        Task<long> IncrementAsync(string key);

        Task<long> IncrementByAsync(string key, long incrementValue);

        Task<double> IncrementByFloatAsync(string key, double incrementValue);

        Task<long> DecrementAsync(string key);

        Task<long> DecrementByAsync(string key, long decrementValue);

        Task<bool> HashSetAsync(string hashKey, string field, string value);

        Task HashSetBatchAsync(string hashKey, Dictionary<string, string> entries);

        bool HashSetBatch(string hashKey, Dictionary<string, string> entries);

        string HashGet(string hashKey, string field);

        Task<string> HashGetAsync(string hashKey, string field);

        Task<T> HashGetAsync<T>(string hashKey, string field);

        Task<Dictionary<string, string>> HashGetAllAsync(string hashKey);

        Task<long> HashDeleteAsync(string hashKey, params string[] fields);

        Task<bool> HashExistsAsync(string hashKey, string field);

        Task<long> HashIncrementAsync(string hashKey, string field, long incrementValue = 1);

        Task<long> ListLeftPushAsync(string listKey, string value);

        Task<long> ListRightPushAsync(string listKey, string value);

        Task<string?> ListLeftPopAsync(string listKey);

        Task<string?> ListRightPopAsync(string listKey);

        Task<string[]> ListRangeAsync(string listKey, int start = 0, int stop = -1);

        Task<long> ListLengthAsync(string listKey);

        Task ListTrimAsync(string listKey, int start, int stop);

        Task<bool> SetAddAsync(string setKey, string value);

        Task<long> SetAddBatchAsync(string setKey, params string[] values);

        Task<string[]> SetMembersAsync(string setKey);

        Task<bool> SetContainsAsync(string setKey, string value);

        Task<bool> SetRemoveAsync(string setKey, string value);

        Task<long> SetLengthAsync(string setKey);

        Task<string?> SetRandomMemberAsync(string setKey);

        Task<bool> SortedSetAddAsync(string sortedSetKey, string value, double score);

        Task<long> SortedSetAddBatchAsync(string sortedSetKey, Dictionary<string, double> entries);

        Task<string[]> SortedSetRangeByScoreAsync(string sortedSetKey, double startScore, double stopScore, Order order = Order.Ascending);

        Task<string[]> SortedSetRangeByRankAsync(string sortedSetKey, long startRank, long stopRank, Order order = Order.Ascending);

        Task<double?> SortedSetScoreAsync(string sortedSetKey, string value);

        Task<double> SortedSetIncrementAsync(string sortedSetKey, string value, double increment = 1);

        Task<bool> SortedSetRemoveAsync(string sortedSetKey, string value);

        Task<long> SortedSetLengthAsync(string sortedSetKey);

        Task<bool> AcquireLockAsync(string lockKey, string lockValue, int expiryMilliseconds = 30000);

        Task<bool> ReleaseLockAsync(string lockKey, string lockValue);

        Task<bool> ExtendLockAsync(string lockKey, string lockValue, int additionalMilliseconds = 30000);

        Task<string?> QueryLockAsync(string lockKey);

        Task<bool> TryLockAsync(string lockKey, int expiryMilliseconds, Func<Task> action);

        Task<string?> AcquireLockWithRetryAsync(string lockKey, int expiryMilliseconds = 30000, int retryCount = 3, int retryDelayMilliseconds = 100);

        Task<bool> ReleaseLockWithValueAsync(string lockKey, string lockValue);

        Task<long> PublishAsync(RedisChannel channel, string message);

        Task<long> PublishAsync(string channel, string message);

        Task<IEnumerable<RedisChannel>> SubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue> handler);

        Task SubscribeAsync(string channel, Action<RedisChannel, RedisValue> handler);

        Task SubscribePatternAsync(string pattern, Action<RedisChannel, RedisValue> handler);

        Task UnsubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue>? handler = null);

        Task UnsubscribeAsync(string channel, Action<RedisChannel, RedisValue>? handler = null);

        Task UnsubscribeAllAsync();

        ISubscriber GetSubscriber();

        Task<ChannelMessageQueue> CreateSubscriberQueueAsync(string channel);

        IBatch CreateBatch();

        ITransaction CreateTransaction();

        Task<bool> FlushDatabaseAsync();

        Task<long> GetDatabaseSizeAsync();
    }
}
