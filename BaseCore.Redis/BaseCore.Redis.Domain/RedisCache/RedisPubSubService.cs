using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BaseCore.Redis
{
    /// <summary>
    /// Redis 发布/订阅服务
    /// </summary>
    /// <remarks>
    /// 由 <see cref="RedisService"/> 统一持有，发布消息使用同一个 <see cref="IDatabase"/> 实例，
    /// 订阅相关操作使用同一个 <see cref="IConnectionMultiplexer"/>（ISubscriber 只能从连接复用器获取）。
    /// 本类只负责从 <see cref="RedisService"/> 搬移过来的原有实现，方法语义与原来完全一致。
    /// </remarks>
    public class RedisPubSubService
    {
        private readonly IDatabase _db;
        private readonly IConnectionMultiplexer _connectionMultiplexer;
        private readonly ILogger<RedisService> _logger;

        /// <summary>
        /// 初始化发布/订阅服务实例
        /// </summary>
        /// <param name="db">与 <see cref="RedisService"/> 相同的数据库操作实例</param>
        /// <param name="connectionMultiplexer">与 <see cref="RedisService"/> 相同的连接复用器</param>
        /// <param name="logger">日志组件（与 <see cref="RedisService"/> 共用同一个日志分类）</param>
        public RedisPubSubService(IDatabase db, IConnectionMultiplexer connectionMultiplexer, ILogger<RedisService> logger)
        {
            _db = db;
            _connectionMultiplexer = connectionMultiplexer;
            _logger = logger;
        }

        #region 发布/订阅

        /// <summary>
        /// 发布消息到频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        /// <example>
        /// <code>
        /// // 方式1：使用字符串
        /// await pubSub.PublishAsync("user:notifications", "新用户注册");
        /// 
        /// // 方式2：使用RedisChannel（支持模式匹配）
        /// var channel = new RedisChannel("user:*", RedisChannel.PatternMode.Pattern);
        /// await pubSub.PublishAsync(channel, "用户事件");
        /// </code>
        /// </example>
        public async Task<long> PublishAsync(RedisChannel channel, string message)
        {
            try
            {
                return await _db.PublishAsync(channel, message);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PUBLISH操作失败，Channel: {Channel}", channel);
                return -1;
            }
        }

        /// <summary>
        /// 发布消息到频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="message">消息内容</param>
        /// <returns>返回接收到消息的订阅者数量</returns>
        public async Task<long> PublishAsync(string channel, string message)
        {
            try
            {
                var channelRedis = RedisChannelHelper.Literal(channel);

                return await PublishAsync(channelRedis, message);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PUBLISH操作失败，Channel: {Channel}", channel);
                return -1;
            }
        }

        /// <summary>
        /// 订阅频道
        /// </summary>
        /// <param name="channel">频道名称（支持字符串或RedisChannel类型）</param>
        /// <param name="handler">消息处理委托，参数：频道、消息</param>
        /// <returns>订阅者对象，可用于取消订阅</returns>
        /// <example>
        /// <code>
        /// // 订阅单个频道
        /// var subscriber = await pubSub.SubscribeAsync("user:notifications", (channel, message) =>
        /// {
        ///     Console.WriteLine($"收到消息：{message}");
        /// });
        /// 
        /// // 订阅模式匹配频道（需要先启用Redis的psubscribe功能）
        /// var patternChannel = new RedisChannel("user:*", RedisChannel.PatternMode.Pattern);
        /// var patternSubscriber = await pubSub.SubscribeAsync(patternChannel, (channel, message) =>
        /// {
        ///     Console.WriteLine($"模式匹配频道 {channel} 收到消息：{message}");
        /// });
        /// </code>
        /// </example>
        public async Task<IEnumerable<RedisChannel>> SubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.SubscribeAsync(channel, handler);
                return new[] { channel };
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 订阅频道（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        public async Task SubscribeAsync(string channel, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channelRedis = RedisChannelHelper.Literal(channel);
                await subscriber.SubscribeAsync(channelRedis, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis SUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 订阅频道（支持通配符模式）
        /// </summary>
        /// <param name="pattern">匹配模式，如 "user:*" 匹配所有user.开头的频道</param>
        /// <param name="handler">消息处理委托</param>
        /// <returns>订阅者对象</returns>
        /// <remarks>
        /// 注意：使用模式订阅需要使用 PSubscribe 命令
        /// </remarks>
        public async Task SubscribePatternAsync(string pattern, Action<RedisChannel, RedisValue> handler)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channel = new RedisChannel(pattern, RedisChannel.PatternMode.Pattern);
                await subscriber.SubscribeAsync(channel, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis PSUBSCRIBE操作失败，Pattern: {Pattern}", pattern);
                throw;
            }
        }

        /// <summary>
        /// 取消订阅
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <param name="handler">可选：要取消的特定处理委托</param>
        public async Task UnsubscribeAsync(RedisChannel channel, Action<RedisChannel, RedisValue>? handler = null)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.UnsubscribeAsync(channel, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 取消订阅（字符串方式）
        /// </summary>
        /// <param name="channel">频道名称</param>
        public async Task UnsubscribeAsync(string channel, Action<RedisChannel, RedisValue>? handler = null)
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                var channelRedis = RedisChannelHelper.Literal(channel);
                await UnsubscribeAsync(channelRedis, handler);
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE操作失败，Channel: {Channel}", channel);
                throw;
            }
        }

        /// <summary>
        /// 取消所有订阅
        /// </summary>
        public async Task UnsubscribeAllAsync()
        {
            try
            {
                var subscriber = _connectionMultiplexer.GetSubscriber();
                await subscriber.UnsubscribeAllAsync();
            }
            catch (RedisException ex)
            {
                _logger.LogError(ex, "Redis UNSUBSCRIBE ALL操作失败");
                throw;
            }
        }

        /// <summary>
        /// 获取订阅者实例（用于高级订阅操作）
        /// </summary>
        /// <returns>返回ISubscriber实例，可用于批量订阅等高级操作</returns>
        public ISubscriber GetSubscriber()
        {
            return _connectionMultiplexer.GetSubscriber();
        }

        /// <summary>
        /// 创建可等待的订阅者（支持异步枚举）
        /// </summary>
        /// <param name="channel">频道名称</param>
        /// <returns>返回ChannelMessageQueue，可以用await foreach消费消息</returns>
        /// <example>
        /// <code>
        /// var queue = await pubSub.CreateSubscriberQueueAsync("notifications");
        /// await foreach (var message in queue)
        /// {
        ///     Console.WriteLine($"收到消息：{message.Message}");
        /// }
        /// </code>
        /// </example>
        public async Task<ChannelMessageQueue> CreateSubscriberQueueAsync(string channel)
        {
            var subscriber = _connectionMultiplexer.GetSubscriber();
            var channelRedis = RedisChannelHelper.Literal(channel);

            var queue = await subscriber.SubscribeAsync(channelRedis);
            return queue;
        }

        #endregion
    }
}
