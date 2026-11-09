using Furion.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis缓存服务，提供常用的Redis操作方法
    /// </summary>
    /// <remarks>
    /// 本类是调用方唯一入口（<see cref="IScoped"/> / <see cref="IRedisService"/>），
    /// 负责连接会话（库号、<see cref="RedisDb"/>、<see cref="Server"/>）的获取，
    /// 并把具体实现按职责委托给专注的子服务：
    /// <see cref="RedisStringService"/>、<see cref="RedisKeyService"/>、<see cref="RedisBatchService"/>、
    /// <see cref="RedisHashService"/>、<see cref="RedisListService"/>、<see cref="RedisSetService"/>、
    /// <see cref="RedisSortedSetService"/>、<see cref="RedisLockService"/>、<see cref="RedisPubSubService"/>、
    /// <see cref="RedisServerService"/>。
    /// 所有子服务都复用同一个 <see cref="IDatabase"/>（和 <see cref="IConnectionMultiplexer"/>），
    /// 因此库号、序列化方式、异常处理、TTL 语义与拆分前完全一致。
    /// <para>使用示例：</para>
    /// <code>
    /// public class UserService
    /// {
    ///     private readonly RedisService _redisService;
    ///     
    ///     public UserService(RedisService redisService)
    ///     {
    ///         _redisService = redisService;
    ///     }
    /// }
    /// </code>
    /// </remarks>
    public abstract class RedisService : IScoped, IRedisService
    {
        private readonly ILogger<RedisService> _logger;
        private readonly IConnectionMultiplexer _connectionMultiplexer;
        private readonly int _dbIndex;

        /// <summary>
        /// 获取Redis数据库操作实例，用于执行原生Redis命令
        /// </summary>
        /// <remarks>
        /// 当封装的方法不满足需求时，可以直接使用此属性调用StackExchange.Redis的所有原生方法
        /// </remarks>
        public IDatabase RedisDb { get; private set; }

        /// <summary>
        /// 获取Redis服务器信息
        /// </summary>
        public IServer Server { get; private set; }

        /// <summary>
        /// 字符串 / 对象序列化操作服务
        /// </summary>
        public RedisStringService Strings { get; }

        /// <summary>
        /// 键管理（存在性、删除、过期、扫描、重命名）与计数器操作服务
        /// </summary>
        public RedisKeyService Keys { get; }

        /// <summary>
        /// 批量操作（批量 set/get/delete）与管道、事务服务
        /// </summary>
        public RedisBatchService Batches { get; }

        /// <summary>
        /// Hash（哈希）操作服务
        /// </summary>
        public RedisHashService Hashes { get; }

        /// <summary>
        /// List（列表）操作服务
        /// </summary>
        public RedisListService Lists { get; }

        /// <summary>
        /// Set（无序集合）操作服务
        /// </summary>
        public RedisSetService Sets { get; }

        /// <summary>
        /// SortedSet（有序集合）操作服务
        /// </summary>
        public RedisSortedSetService SortedSets { get; }

        /// <summary>
        /// 分布式锁操作服务
        /// </summary>
        public RedisLockService Locks { get; }

        /// <summary>
        /// 发布/订阅操作服务
        /// </summary>
        public RedisPubSubService PubSub { get; }

        /// <summary>
        /// 服务器级操作服务（清空数据库、统计键数量等）
        /// </summary>
        public RedisServerService ServerOps { get; }

        /// <summary>
        /// 初始化Redis服务实例
        /// </summary>
        /// <param name="dbIndex">数据库索引，默认使用0号数据库，传入-1或null时使用默认值0</param>
        /// <param name="connectionMultiplexer">Redis 连接；为空时从容器定位（<see cref="ServiceResolver"/>）</param>
        /// <param name="logger">日志；为空时从容器定位</param>
        /// <exception cref="InvalidOperationException">当Redis连接未注册时抛出</exception>
        public RedisService(int dbIndex = -1, IConnectionMultiplexer? connectionMultiplexer = null, ILogger<RedisService>? logger = null)
        {
            _connectionMultiplexer = connectionMultiplexer
                ?? ServiceResolver.Get<IConnectionMultiplexer>()
                ?? throw new InvalidOperationException("Redis连接未注册，请在Startup中注册Redis服务");

            _dbIndex = dbIndex >= 0 ? dbIndex : 0;
            RedisDb = _connectionMultiplexer.GetDatabase(_dbIndex);
            Server = _connectionMultiplexer.GetServer(_connectionMultiplexer.GetEndPoints().First());
            _logger = logger ?? ServiceResolver.Get<ILogger<RedisService>>() ?? NullLogger<RedisService>.Instance;

            // 所有子服务复用同一个数据库实例与连接，库号语义保持一致
            Strings = new RedisStringService(RedisDb, _logger);
            Keys = new RedisKeyService(RedisDb, _connectionMultiplexer, _logger);
            Batches = new RedisBatchService(RedisDb, _logger);
            Hashes = new RedisHashService(RedisDb, _logger);
            Lists = new RedisListService(RedisDb, _logger);
            Sets = new RedisSetService(RedisDb, _logger);
            SortedSets = new RedisSortedSetService(RedisDb, _logger);
            Locks = new RedisLockService(RedisDb, _logger);
            PubSub = new RedisPubSubService(RedisDb, _connectionMultiplexer, _logger);
            ServerOps = new RedisServerService(Server, _dbIndex, _logger);
        }

        #region 基础键值对操作 (String类型)

        /// <summary>
        /// 获取指定键的字符串值
        /// </summary>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回键对应的字符串值，如果键不存在则返回null</returns>
        public async Task<string?> GetStringAsync(string key) => await Strings.GetStringAsync(key);

        /// <summary>
        /// 设置键值对（永不过期）
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        public async Task<bool> SetStringAsync(string key, string value) => await Strings.SetStringAsync(key, value);

        /// <summary>
        /// 设置键值对并指定过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public bool SetTTL(string key, string value, int expirySeconds, bool keepTtl = true) => Strings.SetTTL(key, value, expirySeconds, keepTtl);

        /// <summary>
        /// 设置键值对并指定过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，否则返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public async Task<bool> SetTTLAsync(string key, string value, int expirySeconds, bool keepTtl = true) => await Strings.SetTTLAsync(key, value, expirySeconds, keepTtl);

        /// <summary>
        /// 设置键值对（仅在键不存在时）
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="value">要设置的字符串值</param>
        /// <param name="expirySeconds">可选的过期时间（秒）</param>
        /// <returns>如果设置成功返回true（键不存在），如果键已存在返回false</returns>
        public async Task<bool> SetIfNotExistsAsync(string key, string value, int? expirySeconds = null) => await Strings.SetIfNotExistsAsync(key, value, expirySeconds);

        /// <summary>
        /// 为键追加字符串值
        /// </summary>
        /// <param name="key">要追加的键名</param>
        /// <param name="value">要追加的字符串</param>
        /// <returns>返回追加后字符串的长度</returns>
        public async Task<long> AppendStringAsync(string key, string value) => await Strings.AppendStringAsync(key, value);

        /// <summary>
        /// 获取字符串值的长度
        /// </summary>
        /// <param name="key">要查询的键名</param>
        /// <returns>返回字符串的长度，如果键不存在返回0</returns>
        public async Task<long> GetStringLengthAsync(string key) => await Strings.GetStringLengthAsync(key);

        #endregion

        #region 对象序列化操作

        /// <summary>
        /// 存储对象（自动JSON序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">存储的键名</param>
        /// <param name="value">要存储的对象</param>
        /// <param name="expirySeconds">可选的过期时间（秒），不指定则永不过期</param>
        /// <returns>如果存储成功返回true，否则返回false</returns>
        public async Task<bool> SetObjectAsync<T>(string key, T value, int? expirySeconds = null) => await Strings.SetObjectAsync(key, value, expirySeconds);

        /// <summary>
        /// 获取对象（自动JSON反序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回反序列化的对象，如果键不存在或反序列化失败则返回default(T)</returns>
        public async Task<T?> GetObjectAsync<T>(string key) => await Strings.GetObjectAsync<T>(key);

        /// <summary>
        /// 获取对象（自动JSON反序列化）
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="key">要获取的键名</param>
        /// <returns>返回反序列化的对象，如果键不存在或反序列化失败则返回default(T)</returns>
        public T? GetObject<T>(string key) => Strings.GetObject<T>(key);

        #endregion

        #region 批量操作

        /// <summary>
        /// 批量获取多个键的字符串值
        /// </summary>
        /// <param name="keys">要获取的键名数组</param>
        /// <returns>返回与键顺序对应的字符串数组，不存在的键对应null</returns>
        public async Task<string?[]> GetStringsAsync(params string[] keys) => await Batches.GetStringsAsync(keys);

        /// <summary>
        /// 批量设置多个键值对
        /// </summary>
        /// <param name="keyValues">键值对字典</param>
        /// <returns>如果所有键都设置成功返回true，否则返回false</returns>
        public async Task<bool> SetStringsAsync(Dictionary<string, string> keyValues) => await Batches.SetStringsAsync(keyValues);

        /// <summary>
        /// 批量删除多个键
        /// </summary>
        /// <param name="keys">要删除的键名数组</param>
        /// <returns>返回成功删除的键数量</returns>
        public async Task<long> DeleteKeysAsync(params string[] keys) => await Batches.DeleteKeysAsync(keys);

        #endregion

        #region 键管理操作

        /// <summary>
        /// 检查键是否存在
        /// </summary>
        /// <param name="key">要检查的键名</param>
        /// <returns>如果键存在返回true，否则返回false</returns>
        public bool KeyExists(string key) => Keys.KeyExists(key);

        /// <summary>
        /// 检查键是否存在
        /// </summary>
        /// <param name="key">要检查的键名</param>
        /// <returns>如果键存在返回true，否则返回false</returns>
        public async Task<bool> KeyExistsAsync(string key) => await Keys.KeyExistsAsync(key);

        /// <summary>
        /// 删除指定键
        /// </summary>
        /// <param name="key">要删除的键名</param>
        /// <returns>如果删除成功返回true，如果键不存在返回false</returns>
        public async Task<bool> DeleteKeyAsync(string key) => await Keys.DeleteKeyAsync(key);

        /// <summary>
        /// 获取指定键的剩余过期时间
        /// </summary>
        /// <param name="key">要查询的键名</param>
        /// <returns>
        /// 返回剩余过期时间（TimeSpan），可能的值：
        /// - null: 键不存在
        /// - TimeSpan.MaxValue: 键存在但没有设置过期时间
        /// - 其他: 具体的剩余时间
        /// </returns>
        public async Task<TimeSpan?> GetKeyTTLAsync(string key) => await Keys.GetKeyTTLAsync(key);

        /// <summary>
        /// 设置键的过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，如果键不存在返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public bool SetKeyExpiry(string key, int expirySeconds) => Keys.SetKeyExpiry(key, expirySeconds);

        /// <summary>
        /// 设置键的过期时间
        /// </summary>
        /// <param name="key">要设置的键名</param>
        /// <param name="expirySeconds">过期时间（秒），必须大于0</param>
        /// <returns>如果设置成功返回true，如果键不存在返回false</returns>
        /// <exception cref="ArgumentException">当expirySeconds小于等于0时抛出</exception>
        public async Task<bool> SetKeyExpiryAsync(string key, int expirySeconds) => await Keys.SetKeyExpiryAsync(key, expirySeconds);

        /// <summary>
        /// 移除键的过期时间，使其永不过期
        /// </summary>
        /// <param name="key">要移除过期时间的键名</param>
        /// <returns>如果移除成功返回true，如果键不存在或没有过期时间返回false</returns>
        public async Task<bool> RemoveKeyExpiryAsync(string key) => await Keys.RemoveKeyExpiryAsync(key);

        /// <summary>
        /// 重命名键
        /// </summary>
        /// <param name="oldKey">原键名</param>
        /// <param name="newKey">新键名</param>
        /// <returns>如果重命名成功返回true，否则返回false</returns>
        public async Task<bool> RenameKeyAsync(string oldKey, string newKey) => await Keys.RenameKeyAsync(oldKey, newKey);

        /// <summary>
        /// 获取匹配指定模式的键列表
        /// </summary>
        /// <param name="pattern">匹配模式，支持通配符 *（任意字符）和 ?（单个字符）</param>
        /// <returns>返回匹配的键名列表</returns>
        /// <remarks>注意：在生产环境中慎用，keys命令可能会阻塞Redis</remarks>
        public async Task<string[]> GetKeysAsync(string pattern) => await Keys.GetKeysAsync(pattern);

        #endregion

        #region 数值操作（计数器）

        /// <summary>
        /// 将键对应的数值增加1（如果键不存在则从0开始）
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <returns>返回递增后的值</returns>
        public async Task<long> IncrementAsync(string key) => await Keys.IncrementAsync(key);

        /// <summary>
        /// 将键对应的数值增加指定的步长
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <param name="incrementValue">增加的步长值</param>
        /// <returns>返回递增后的值</returns>
        public async Task<long> IncrementByAsync(string key, long incrementValue) => await Keys.IncrementByAsync(key, incrementValue);

        /// <summary>
        /// 将键对应的浮点数值增加指定的步长
        /// </summary>
        /// <param name="key">要递增的键名</param>
        /// <param name="incrementValue">增加的步长值（浮点数）</param>
        /// <returns>返回递增后的值</returns>
        public async Task<double> IncrementByFloatAsync(string key, double incrementValue) => await Keys.IncrementByFloatAsync(key, incrementValue);

        /// <summary>
        /// 将键对应的数值减少1
        /// </summary>
        /// <param name="key">要递减的键名</param>
        /// <returns>返回递减后的值</returns>
        public async Task<long> DecrementAsync(string key) => await Keys.DecrementAsync(key);

        /// <summary>
        /// 将键对应的数值减少指定的步长
        /// </summary>
        /// <param name="key">要递减的键名</param>
        /// <param name="decrementValue">减少的步长值</param>
        /// <returns>返回递减后的值</returns>
        public async Task<long> DecrementByAsync(string key, long decrementValue) => await Keys.DecrementByAsync(key, decrementValue);

        #endregion

        #region Hash操作

        /// <summary>
        /// 设置Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <param name="value">字段值</param>
        /// <returns>如果是新字段返回true，更新现有字段返回false</returns>
        public async Task<bool> HashSetAsync(string hashKey, string field, string value) => await Hashes.HashSetAsync(hashKey, field, value);

        /// <summary>
        /// 批量设置Hash字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="entries">字段和值的键值对</param>
        public async Task HashSetBatchAsync(string hashKey, Dictionary<string, string> entries) => await Hashes.HashSetBatchAsync(hashKey, entries);

        /// <summary>
        /// 批量设置Hash字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="entries">字段和值的键值对</param>
        public bool HashSetBatch(string hashKey, Dictionary<string, string> entries) => Hashes.HashSetBatch(hashKey, entries);

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public string HashGet(string hashKey, string field) => Hashes.HashGet(hashKey, field);

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public async Task<string> HashGetAsync(string hashKey, string field) => await Hashes.HashGetAsync(hashKey, field);

        /// <summary>
        /// 获取Hash字段的值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>返回字段值，如果字段不存在返回null</returns>
        public async Task<T> HashGetAsync<T>(string hashKey, string field) => await Hashes.HashGetAsync<T>(hashKey, field);

        /// <summary>
        /// 获取Hash的所有字段和值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <returns>返回字典，如果Hash不存在返回空字典</returns>
        public async Task<Dictionary<string, string>> HashGetAllAsync(string hashKey) => await Hashes.HashGetAllAsync(hashKey);

        /// <summary>
        /// 删除Hash的一个或多个字段
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="fields">要删除的字段名数组</param>
        /// <returns>返回成功删除的字段数量</returns>
        public async Task<long> HashDeleteAsync(string hashKey, params string[] fields) => await Hashes.HashDeleteAsync(hashKey, fields);

        /// <summary>
        /// 判断Hash字段是否存在
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <returns>如果字段存在返回true，否则返回false</returns>
        public async Task<bool> HashExistsAsync(string hashKey, string field) => await Hashes.HashExistsAsync(hashKey, field);

        /// <summary>
        /// 为Hash字段值增加指定数值
        /// </summary>
        /// <param name="hashKey">Hash的键名</param>
        /// <param name="field">字段名</param>
        /// <param name="incrementValue">增加的值</param>
        /// <returns>返回增加后的值</returns>
        public async Task<long> HashIncrementAsync(string hashKey, string field, long incrementValue = 1) => await Hashes.HashIncrementAsync(hashKey, field, incrementValue);

        #endregion

        #region List操作

        /// <summary>
        /// 从列表左侧推入元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="value">要推入的值</param>
        /// <returns>返回推入后列表的长度</returns>
        public async Task<long> ListLeftPushAsync(string listKey, string value) => await Lists.ListLeftPushAsync(listKey, value);

        /// <summary>
        /// 从列表右侧推入元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="value">要推入的值</param>
        /// <returns>返回推入后列表的长度</returns>
        public async Task<long> ListRightPushAsync(string listKey, string value) => await Lists.ListRightPushAsync(listKey, value);

        /// <summary>
        /// 从列表左侧弹出元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回弹出的值，如果列表为空返回null</returns>
        public async Task<string?> ListLeftPopAsync(string listKey) => await Lists.ListLeftPopAsync(listKey);

        /// <summary>
        /// 从列表右侧弹出元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回弹出的值，如果列表为空返回null</returns>
        public async Task<string?> ListRightPopAsync(string listKey) => await Lists.ListRightPopAsync(listKey);

        /// <summary>
        /// 获取列表指定范围的元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="start">起始索引（从0开始）</param>
        /// <param name="stop">结束索引（-1表示到列表末尾）</param>
        /// <returns>返回元素列表</returns>
        public async Task<string[]> ListRangeAsync(string listKey, int start = 0, int stop = -1) => await Lists.ListRangeAsync(listKey, start, stop);

        /// <summary>
        /// 获取列表长度
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <returns>返回列表长度，如果列表不存在返回0</returns>
        public async Task<long> ListLengthAsync(string listKey) => await Lists.ListLengthAsync(listKey);

        /// <summary>
        /// 修剪列表，只保留指定范围内的元素
        /// </summary>
        /// <param name="listKey">列表的键名</param>
        /// <param name="start">起始索引</param>
        /// <param name="stop">结束索引</param>
        public async Task ListTrimAsync(string listKey, int start, int stop) => await Lists.ListTrimAsync(listKey, start, stop);

        #endregion

        #region Set操作（无序集合）

        /// <summary>
        /// 向集合添加元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要添加的值</param>
        /// <returns>如果是新元素返回true，如果元素已存在返回false</returns>
        public async Task<bool> SetAddAsync(string setKey, string value) => await Sets.SetAddAsync(setKey, value);

        /// <summary>
        /// 批量向集合添加元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="values">要添加的值数组</param>
        /// <returns>返回成功添加的元素数量</returns>
        public async Task<long> SetAddBatchAsync(string setKey, params string[] values) => await Sets.SetAddBatchAsync(setKey, values);

        /// <summary>
        /// 获取集合中的所有元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SetMembersAsync(string setKey) => await Sets.SetMembersAsync(setKey);

        /// <summary>
        /// 判断元素是否在集合中
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要检查的值</param>
        /// <returns>如果存在返回true，否则返回false</returns>
        public async Task<bool> SetContainsAsync(string setKey, string value) => await Sets.SetContainsAsync(setKey, value);

        /// <summary>
        /// 从集合中移除元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <param name="value">要移除的值</param>
        /// <returns>如果移除成功返回true，如果元素不存在返回false</returns>
        public async Task<bool> SetRemoveAsync(string setKey, string value) => await Sets.SetRemoveAsync(setKey, value);

        /// <summary>
        /// 获取集合的元素数量
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回集合的大小</returns>
        public async Task<long> SetLengthAsync(string setKey) => await Sets.SetLengthAsync(setKey);

        /// <summary>
        /// 随机获取集合中的一个元素
        /// </summary>
        /// <param name="setKey">集合的键名</param>
        /// <returns>返回随机元素，如果集合为空返回null</returns>
        public async Task<string?> SetRandomMemberAsync(string setKey) => await Sets.SetRandomMemberAsync(setKey);

        #endregion

        #region Sorted Set操作（有序集合）

        /// <summary>
        /// 向有序集合添加元素（带分数）
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <param name="score">分数（用于排序）</param>
        /// <returns>如果是新元素返回true，更新已有元素返回false</returns>
        public async Task<bool> SortedSetAddAsync(string sortedSetKey, string value, double score) => await SortedSets.SortedSetAddAsync(sortedSetKey, value, score);

        /// <summary>
        /// 批量向有序集合添加元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="entries">元素和分数的键值对</param>
        /// <returns>返回成功添加的元素数量</returns>
        public async Task<long> SortedSetAddBatchAsync(string sortedSetKey, Dictionary<string, double> entries) => await SortedSets.SortedSetAddBatchAsync(sortedSetKey, entries);

        /// <summary>
        /// 获取有序集合中指定分数范围的元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="startScore">起始分数（包含）</param>
        /// <param name="stopScore">结束分数（包含）</param>
        /// <param name="order">排序方式（默认升序）</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SortedSetRangeByScoreAsync(string sortedSetKey, double startScore, double stopScore, Order order = Order.Ascending) => await SortedSets.SortedSetRangeByScoreAsync(sortedSetKey, startScore, stopScore, order);

        /// <summary>
        /// 获取有序集合中指定排名范围的元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="startRank">起始排名（从0开始）</param>
        /// <param name="stopRank">结束排名</param>
        /// <param name="order">排序方式（默认升序）</param>
        /// <returns>返回元素数组</returns>
        public async Task<string[]> SortedSetRangeByRankAsync(string sortedSetKey, long startRank, long stopRank, Order order = Order.Ascending) => await SortedSets.SortedSetRangeByRankAsync(sortedSetKey, startRank, stopRank, order);

        /// <summary>
        /// 获取元素的分数
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <returns>返回分数，如果元素不存在返回null</returns>
        public async Task<double?> SortedSetScoreAsync(string sortedSetKey, string value) => await SortedSets.SortedSetScoreAsync(sortedSetKey, value);

        /// <summary>
        /// 增加元素的分数
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">元素值</param>
        /// <param name="increment">增加的分数</param>
        /// <returns>返回增加后的分数</returns>
        public async Task<double> SortedSetIncrementAsync(string sortedSetKey, string value, double increment = 1) => await SortedSets.SortedSetIncrementAsync(sortedSetKey, value, increment);

        /// <summary>
        /// 从有序集合中移除元素
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <param name="value">要移除的元素值</param>
        /// <returns>如果移除成功返回true，否则返回false</returns>
        public async Task<bool> SortedSetRemoveAsync(string sortedSetKey, string value) => await SortedSets.SortedSetRemoveAsync(sortedSetKey, value);

        /// <summary>
        /// 获取有序集合的元素数量
        /// </summary>
        /// <param name="sortedSetKey">有序集合的键名</param>
        /// <returns>返回有序集合的大小</returns>
        public async Task<long> SortedSetLengthAsync(string sortedSetKey) => await SortedSets.SortedSetLengthAsync(sortedSetKey);

        #endregion

        #region 分布式锁（使用内置方法）

        /// <summary>
        /// 尝试获取分布式锁
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">锁的唯一标识（建议使用GUID）</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒），防止死锁</param>
        /// <returns>如果获取锁成功返回true，否则返回false</returns>
        public async Task<bool> AcquireLockAsync(string lockKey, string lockValue, int expiryMilliseconds = 30000) => await Locks.AcquireLockAsync(lockKey, lockValue, expiryMilliseconds);

        /// <summary>
        /// 释放分布式锁（需要匹配锁的值，防止误删其他客户端的锁）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">创建锁时设置的唯一标识</param>
        /// <returns>如果释放成功返回true，否则返回false</returns>
        /// <remarks>
        /// LockReleaseAsync 方法内部保证原子性：只有当key存在且值匹配时才会释放
        /// </remarks>
        public async Task<bool> ReleaseLockAsync(string lockKey, string lockValue) => await Locks.ReleaseLockAsync(lockKey, lockValue);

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
        public async Task<bool> ExtendLockAsync(string lockKey, string lockValue, int additionalMilliseconds = 30000) => await Locks.ExtendLockAsync(lockKey, lockValue, additionalMilliseconds);

        /// <summary>
        /// 查询锁的当前持有者
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <returns>返回持有者的标识，如果没有锁则返回RedisValue.Null</returns>
        public async Task<string?> QueryLockAsync(string lockKey) => await Locks.QueryLockAsync(lockKey);

        /// <summary>
        /// 尝试获取锁并自动释放（推荐使用方式）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒）</param>
        /// <param name="action">获取锁成功后要执行的业务逻辑</param>
        /// <returns>如果成功获取锁并执行了action返回true，否则返回false</returns>
        public async Task<bool> TryLockAsync(string lockKey, int expiryMilliseconds, Func<Task> action) => await Locks.TryLockAsync(lockKey, expiryMilliseconds, action);

        /// <summary>
        /// 尝试获取锁（带重试机制）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="expiryMilliseconds">锁的过期时间（毫秒）</param>
        /// <param name="retryCount">重试次数</param>
        /// <param name="retryDelayMilliseconds">重试间隔（毫秒）</param>
        /// <returns>返回锁的值，如果获取失败返回null</returns>
        public async Task<string?> AcquireLockWithRetryAsync(string lockKey, int expiryMilliseconds = 30000, int retryCount = 3, int retryDelayMilliseconds = 100) => await Locks.AcquireLockWithRetryAsync(lockKey, expiryMilliseconds, retryCount, retryDelayMilliseconds);

        /// <summary>
        /// 释放锁（带锁值验证的重载）
        /// </summary>
        /// <param name="lockKey">锁的键名</param>
        /// <param name="lockValue">锁的唯一标识</param>
        /// <returns>如果释放成功返回true，否则返回false</returns>
        public async Task<bool> ReleaseLockWithValueAsync(string lockKey, string lockValue) => await Locks.ReleaseLockWithValueAsync(lockKey, lockValue);

        #endregion

        #region 发布/订阅

        /// <summary>
        /// 发布消息到频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        public async Task<long> PublishAsync(RedisChannel channel, string message) => await PubSub.PublishAsync(channel, message);

        /// <summary>
        /// 发布消息到频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        public async Task<long> PublishAsync(string channel, string message) => await PubSub.PublishAsync(channel, message);

        /// <summary>
        /// 订阅频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="handler">消息处理委托，参数：频道、消息</param>
        /// <returns>订阅者对象，可用于取消订阅</returns>
        public async Task<IEnumerable<RedisChannel>> SubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue> handler) => await PubSub.SubscribeAsync(channel, handler);

        /// <summary>
        /// 订阅频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        public async Task SubscribeAsync(string channel, Action<RedisChannel, RedisValue> handler) => await PubSub.SubscribeAsync(channel, handler);

        /// <summary>
        /// 订阅频道（支持通配符模式）
        /// </summary>
        /// <param name="pattern">匹配模式，如 "user:*" 匹配所有user.开头的频道</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        /// <remarks>
        /// 注意：使用模式订阅需要使用 PSubscribe 命令
        /// </remarks>
        public async Task SubscribePatternAsync(string pattern, Action<RedisChannel, RedisValue> handler) => await PubSub.SubscribePatternAsync(pattern, handler);

        /// <summary>
        /// 取消订阅
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">可选：要取消的特定处理委托</param>
        public async Task UnsubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue>? handler = null) => await PubSub.UnsubscribeAsync(channel, handler);

        /// <summary>
        /// 取消订阅（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        public async Task UnsubscribeAsync(string channel, Action<RedisChannel, RedisValue>? handler = null) => await PubSub.UnsubscribeAsync(channel, handler);

        /// <summary>
        /// 取消所有订阅
        /// </summary>
        public async Task UnsubscribeAllAsync() => await PubSub.UnsubscribeAllAsync();

        /// <summary>
        /// 获取订阅者实例（用于高级订阅操作）
        /// </summary>
        /// <returns>返回ISubscriber实例，可用于批量订阅等高级操作</returns>
        public ISubscriber GetSubscriber() => PubSub.GetSubscriber();

        /// <summary>
        /// 创建可等待的订阅者（支持异步枚举）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <returns>返回ChannelMessageQueue，可以用await foreach消费消息</returns>
        public async Task<ChannelMessageQueue> CreateSubscriberQueueAsync(string channel) => await PubSub.CreateSubscriberQueueAsync(channel);

        #endregion

        #region 管道和事务

        /// <summary>
        /// 创建批处理操作（管道）
        /// </summary>
        /// <returns>返回IBatch对象，用于批量执行命令</returns>
        public IBatch CreateBatch() => Batches.CreateBatch();

        /// <summary>
        /// 创建事务操作
        /// </summary>
        /// <returns>返回ITransaction对象，用于执行事务命令</returns>
        public ITransaction CreateTransaction() => Batches.CreateTransaction();

        #endregion

        #region 工具方法

        /// <summary>
        /// 生成缓存键（自动添加前缀）
        /// </summary>
        /// <param name="parts">键的各个部分</param>
        /// <returns>返回用冒号连接的缓存键</returns>
        /// <example>
        /// <code>
        /// var key = RedisService.GenerateKey("user", "profile", userId);
        /// // 返回 "user:profile:123"
        /// </code>
        /// </example>
        public static string GenerateKey(params string[] parts)
        {
            return string.Join(":", parts.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>
        /// 清空当前数据库（慎用）
        /// </summary>
        /// <returns>是否清空成功</returns>
        public async Task<bool> FlushDatabaseAsync() => await ServerOps.FlushDatabaseAsync();

        /// <summary>
        /// 获取当前数据库的键数量
        /// </summary>
        /// <returns>返回键的总数</returns>
        public async Task<long> GetDatabaseSizeAsync() => await ServerOps.GetDatabaseSizeAsync();

        #endregion

    }
}
