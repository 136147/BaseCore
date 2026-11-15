using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace BaseCore
{
    /// <summary>
    /// RedisHash扩展
    /// </summary>
    public static class RedisHashExtensions
    {
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// 写入 Redis 时用的序列化选项：中文等非 ASCII 字符按 UTF-8 原样写入，
        /// 不再被默认编码器转成 \uXXXX 转义（否则用 redis 客户端看缓存值全是转义序列，像乱码）。
        /// 反序列化不受影响，编码器只作用于写入。
        /// </summary>
        private static readonly JsonSerializerOptions _jsonWriteOptions = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// 存储对象到 Redis Hash
        /// </summary>
        public static async Task<bool> HashSetObjectAsync<T>(this IDatabase db, string key, T obj,
            TimeSpan? expiry = null)
            where T : class
        {
            // 将对象转换为 HashEntry 数组
            var hashEntries = ConvertToHashEntries(obj);

            // 批量存储
            await db.HashSetAsync(key, hashEntries);

            // 设置过期时间
            if (expiry.HasValue)
            {
                await db.KeyExpireAsync(key, expiry.Value);
            }
            return true;
        }

        /// <summary>
        /// 存储对象到 Redis Hash
        /// </summary>
        public static bool HashSetObject<T>(this IDatabase db, string key, T obj,
            TimeSpan? expiry = null)
            where T : class
        {
            // 将对象转换为 HashEntry 数组
            var hashEntries = ConvertToHashEntries(obj);

            // 批量存储
            db.HashSet(key, hashEntries);

            // 设置过期时间
            if (expiry.HasValue)
            {
                db.KeyExpire(key, expiry.Value);
            }

            return true;
        }

        /// <summary>
        /// 从 Redis Hash 获取对象
        /// </summary>
        public static T? HashGetObject<T>(this IDatabase db, string key)
            where T : class, new()
        {
            var hashEntries = db.HashGetAll(key);
            if (hashEntries.Length == 0) return null;

            return ConvertFromHashEntries<T>(hashEntries);
        }

        /// <summary>
        /// 从 Redis Hash 获取对象
        /// </summary>
        public static async Task<T?> HashGetObjectAsync<T>(this IDatabase db, string key)
            where T : class, new()
        {
            var hashEntries = await db.HashGetAllAsync(key);
            if (hashEntries.Length == 0) return null;

            return ConvertFromHashEntries<T>(hashEntries);
        }

        /// <summary>
        /// 对象转 HashEntry 数组
        /// </summary>
        private static HashEntry[] ConvertToHashEntries<T>(T obj)
        {
            var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);

            var entries = new List<HashEntry>();

            foreach (var prop in properties)
            {
                if (IsSimpleType(prop.PropertyType))
                {
                    var value = prop.GetValue(obj);
                    if (value != null)
                    {
                        // 统一转为 RedisValue 支持的格式
                        RedisValue redisValue = value switch
                        {
                            string s => s,
                            int i => i,
                            long l => l,
                            decimal d => Convert.ToDouble(d),
                            double d => d,
                            float f => f,
                            bool b => b.ToString(),
                            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
                            DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss"),
                            Guid g => g.ToString(),
                            TimeSpan ts => ts.ToString(),
                            _ => value.ToString() ?? string.Empty
                        };
                        entries.Add(new HashEntry(prop.Name, redisValue));
                    }
                    else
                    {
                        entries.Add(new HashEntry(prop.Name, string.Empty));
                    }
                }
                else
                {
                    // 复杂类型序列化为 JSON（用宽松编码器，中文原样写入，Redis 里直接可读）
                    var value = JsonSerializer.Serialize(prop.GetValue(obj), _jsonWriteOptions);
                    entries.Add(new HashEntry(prop.Name, value));
                }
            }

            return entries.ToArray();
        }

        private static T ConvertFromHashEntries<T>(HashEntry[] entries) where T : class, new()
        {
            var result = new T();
            var properties = typeof(T).GetProperties();

            foreach (var entry in entries)
            {
                var fieldName = entry.Name.ToString();
                var value = entry.Value.ToString();

                var property = properties.FirstOrDefault(p =>
                    string.Equals(p.Name, fieldName, StringComparison.OrdinalIgnoreCase));

                if (property != null && !string.IsNullOrEmpty(value))
                {
                    if (!property.CanWrite)
                    {
                        continue;
                    }

                    var convertedValue = ConvertValue(value, property.PropertyType);
                    property.SetValue(result, convertedValue);
                }
            }

            return result;
        }

        private static object? ConvertValue(string value, Type targetType)
        {
            // 处理可空类型
            var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;

            // 简单类型
            if (underlyingType == typeof(string)) return value;
            if (underlyingType == typeof(int)) return int.Parse(value);
            if (underlyingType == typeof(long)) return long.Parse(value);
            if (underlyingType == typeof(decimal)) return decimal.Parse(value);
            if (underlyingType == typeof(double)) return double.Parse(value);
            if (underlyingType == typeof(bool)) return bool.Parse(value);
            if (underlyingType == typeof(DateTime)) return DateTime.Parse(value);
            if (underlyingType == typeof(Guid)) return Guid.Parse(value);

            // 复杂类型（JSON）
            return JsonSerializer.Deserialize(value, underlyingType, _jsonOptions);
        }

        /// <summary>
        /// 判断是否为简单类型
        /// </summary>
        private static bool IsSimpleType(Type type)
        {
            return type.IsPrimitive ||
                   type == typeof(string) ||
                   type == typeof(bool) ||
                   type == typeof(decimal) ||
                   type == typeof(DateTime) ||
                   type == typeof(DateTimeOffset) ||
                   type == typeof(Guid) ||
                   type == typeof(TimeSpan) ||
                   type == typeof(int) ||
                   type == typeof(long) ||
                   type == typeof(double) ||
                   type == typeof(float);
        }

        /// <summary>
        /// 更新对象的单个字段
        /// </summary>
        public static async Task<bool> HashUpdateFieldAsync(this IDatabase db, string key,
            string fieldName, object value)
        {
            return await db.HashSetAsync(key, fieldName, value?.ToString() ?? "");
        }

        /// <summary>
        /// 更新对象的单个「复杂类型」字段（集合 / 对象），按写入时的同一套 JSON 选项序列化
        /// </summary>
        /// <remarks>
        /// <see cref="HashUpdateFieldAsync"/> 走的是 <c>ToString()</c>，<c>List&lt;string&gt;</c> 会变成
        /// 「System.Collections.Generic.List`1[...]」，读回时反序列化直接失败。需要**只改一个字段、
        /// 不动整条缓存**时（例如刷新登录缓存的权限码快照）必须用本方法：
        /// 整条重写 <c>HashSetObjectAsync</c> 会顺带重置滑动过期时间、并用旧值覆盖并发更新的令牌/在线行。
        /// </remarks>
        public static async Task<bool> HashUpdateJsonFieldAsync(this IDatabase db, string key,
            string fieldName, object? value)
        {
            var json = value is null ? string.Empty : JsonSerializer.Serialize(value, _jsonWriteOptions);

            return await db.HashSetAsync(key, fieldName, json);
        }

        /// <summary>
        /// 获取对象的单个字段
        /// </summary>
        public static async Task<TField?> HashGetFieldAsync<TField>(this IDatabase db, string key, string fieldName)
        {
            var value = await db.HashGetAsync(key, fieldName);
            if (value.IsNull) return default;

            return (TField)Convert.ChangeType(value.ToString(), typeof(TField));
        }

        /// <summary>
        /// 获取对象的单个字段
        /// </summary>
        public static TField? HashGetField<TField>(this IDatabase db, string key, string fieldName)
        {
            var value = db.HashGet(key, fieldName);
            if (value.IsNull) return default;

            return (TField)Convert.ChangeType(value.ToString(), typeof(TField));
        }

    }
}
