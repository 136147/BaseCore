using System;
using System.Collections.Generic;
using System.Text;
using StackExchange.Redis;

namespace BaseCore
{

    /// <summary>
    /// Redis频道创建工具类，提供多种方式创建 RedisChannel
    /// </summary>
    public static class RedisChannelHelper
    {
        #region 基础创建方法

        /// <summary>
        /// 创建精确匹配的频道（不包含通配符）
        /// </summary>
        /// <param name="channelName">频道名称</param>
        /// <returns>RedisChannel实例</returns>
        /// <example>
        /// <code>
        /// var channel = RedisChannelHelper.Literal("user:123:notifications");
        /// await redisService.SubscribeAsync(channel, handler);
        /// </code>
        /// </example>
        public static RedisChannel Literal(string channelName)
        {
            return RedisChannel.Literal(channelName);
        }

        /// <summary>
        /// 创建精确匹配的频道（字节数组方式）
        /// </summary>
        public static RedisChannel Literal(byte[] channelName)
        {
            return RedisChannel.Literal(channelName);
        }

        /// <summary>
        /// 创建模式匹配的频道（支持通配符 *, ?, []）
        /// </summary>
        /// <param name="pattern">匹配模式，如 "user:*" 匹配所有以user:开头的频道</param>
        /// <returns>RedisChannel实例</returns>
        /// <example>
        /// <code>
        /// var pattern = RedisChannelHelper.Pattern("user:*");
        /// await redisService.SubscribeAsync(pattern, handler);
        /// </code>
        /// </example>
        public static RedisChannel Pattern(string pattern)
        {
            return RedisChannel.Pattern(pattern);
        }

        /// <summary>
        /// 创建模式匹配的频道（字节数组方式）
        /// </summary>
        public static RedisChannel Pattern(byte[] pattern)
        {
            return RedisChannel.Pattern(pattern);
        }

        /// <summary>
        /// 创建分片频道（用于Redis集群环境，支持水平扩展）
        /// </summary>
        /// <param name="channelName">频道名称</param>
        /// <returns>RedisChannel实例</returns>
        /// <remarks>
        /// 分片订阅与普通订阅完全分离，分片订阅必须使用分片发布
        /// </remarks>
        /// <example>
        /// <code>
        /// var shardedChannel = RedisChannelHelper.Sharded("user:events");
        /// await redisService.SubscribeAsync(shardedChannel, handler);
        /// </code>
        /// </example>
        public static RedisChannel Sharded(string channelName)
        {
            return RedisChannel.Sharded(channelName);
        }

        #endregion

        #region 带模式控制的创建方法

        /// <summary>
        /// 创建频道，明确指定模式匹配行为
        /// </summary>
        /// <param name="channelName">频道名称</param>
        /// <param name="mode">模式匹配方式</param>
        /// <returns>RedisChannel实例</returns>
        /// <remarks>
        /// PatternMode.Auto: 自动检测（如果包含*则视为模式）
        /// PatternMode.Literal: 精确匹配，不作为模式
        /// PatternMode.Pattern: 强制作为模式匹配
        /// </remarks>
        public static RedisChannel Create(string channelName, RedisChannel.PatternMode mode = RedisChannel.PatternMode.Auto)
        {
            return new RedisChannel(channelName, mode);
        }

        /// <summary>
        /// 创建频道（字节数组），明确指定模式匹配行为
        /// </summary>
        public static RedisChannel Create(byte[] channelName, RedisChannel.PatternMode mode = RedisChannel.PatternMode.Auto)
        {
            return new RedisChannel(channelName, mode);
        }

        #endregion

        #region 键空间通知频道（Keyspace Notifications）

        /// <summary>
        /// 创建单个键的键空间通知频道
        /// </summary>
        /// <param name="key">要监听的键名</param>
        /// <param name="database">数据库索引</param>
        /// <returns>RedisChannel实例</returns>
        /// <example>
        /// <code>
        /// var channel = RedisChannelHelper.KeySpaceChannel("user:123", 0);
        /// await redisService.SubscribeAsync(channel, (ch, msg) =>
        /// {
        ///     Console.WriteLine($"键 {msg} 发生变化");
        /// });
        /// </code>
        /// </example>
        public static RedisChannel KeySpaceChannel(string key, int database)
        {
            return RedisChannel.KeySpaceSingleKey(new RedisKey(key), database);
        }

        /// <summary>
        /// 创建键空间模式通知频道（监听匹配模式的键）
        /// </summary>
        /// <param name="pattern">键的模式，如 "user:*"</param>
        /// <param name="database">数据库索引（可选）</param>
        /// <returns>RedisChannel实例</returns>
        /// <example>
        /// <code>
        /// var channel = RedisChannelHelper.KeySpacePatternChannel("user:*", 0);
        /// await redisService.SubscribeAsync(channel, (ch, msg) =>
        /// {
        ///     Console.WriteLine($"符合模式的键发生变化: {msg}");
        /// });
        /// </code>
        /// </example>
        public static RedisChannel KeySpacePatternChannel(string pattern, int? database = null)
        {
            return RedisChannel.KeySpacePattern(new RedisKey(pattern), database);
        }

        /// <summary>
        /// 创建键空间前缀通知频道
        /// </summary>
        /// <param name="prefix">键前缀</param>
        /// <param name="database">数据库索引（可选）</param>
        /// <returns>RedisChannel实例</returns>
        public static RedisChannel KeySpacePrefixChannel(string prefix, int? database = null)
        {
            return RedisChannel.KeySpacePrefix(new RedisKey(prefix), database);
        }

        #endregion

        #region 键事件通知频道（Keyevent Notifications）

        /// <summary>
        /// 创建键事件通知频道
        /// </summary>
        /// <param name="eventType">事件类型</param>
        /// <param name="database">数据库索引（可选）</param>
        /// <returns>RedisChannel实例</returns>
        /// <example>
        /// <code>
        /// // 监听所有删除事件
        /// var delChannel = RedisChannelHelper.KeyEventChannel(KeyNotificationType.Del, 0);
        /// await redisService.SubscribeAsync(delChannel, (ch, msg) =>
        /// {
        ///     Console.WriteLine($"键被删除: {msg}");
        /// });
        /// 
        /// // 监听所有过期事件
        /// var expiredChannel = RedisChannelHelper.KeyEventChannel(KeyNotificationType.Expired, 0);
        /// await redisService.SubscribeAsync(expiredChannel, (ch, msg) =>
        /// {
        ///     Console.WriteLine($"键过期: {msg}");
        /// });
        /// </code>
        /// </example>
        public static RedisChannel KeyEventChannel(KeyNotificationType eventType, int? database = null)
        {
            return RedisChannel.KeyEvent(eventType, database);
        }

        /// <summary>
        /// 创建自定义键事件通知频道
        /// </summary>
        /// <param name="eventType">事件类型字符串，如 "del", "expired", "set"</param>
        /// <param name="database">数据库索引（可选）</param>
        /// <returns>RedisChannel实例</returns>
        public static RedisChannel KeyEventChannel(string eventType, int? database = null)
        {
            var eventBytes = Encoding.UTF8.GetBytes(eventType);
            return RedisChannel.KeyEvent(eventBytes, database);
        }

        #endregion

        #region 带路由控制的频道

        /// <summary>
        /// 创建带键路由的频道（适用于Redis集群）
        /// </summary>
        /// <param name="channelName">频道名称</param>
        /// <returns>RedisChannel实例</returns>
        /// <remarks>
        /// 在集群环境中，频道会按照类似RedisKey的规则进行路由
        /// 适合有大量频道的场景
        /// </remarks>
        public static RedisChannel WithKeyRouting(string channelName)
        {
            var channel = new RedisChannel(channelName, RedisChannel.PatternMode.Literal);
            return channel.WithKeyRouting();
        }

        #endregion

        #region 便捷方法

        /// <summary>
        /// 创建用户相关的通知频道
        /// </summary>
        /// <param name="userId">用户ID</param>
        /// <param name="type">通知类型</param>
        public static RedisChannel UserNotificationChannel(long userId, string type = "all")
        {
            return Literal($"user:{userId}:notify:{type}");
        }

        /// <summary>
        /// 创建订单相关的事件频道
        /// </summary>
        /// <param name="orderId">订单ID</param>
        public static RedisChannel OrderEventChannel(long orderId)
        {
            return Literal($"order:{orderId}:events");
        }

        /// <summary>
        /// 创建聊天室频道
        /// </summary>
        /// <param name="roomId">房间ID</param>
        public static RedisChannel ChatRoomChannel(string roomId)
        {
            return Literal($"chat:room:{roomId}");
        }

        /// <summary>
        /// 创建全局通知频道（模式匹配）
        /// </summary>
        public static RedisChannel GlobalNotificationPattern()
        {
            return Pattern("notify:*");
        }

        #endregion
    }
}
