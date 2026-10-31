using System;
using System.Collections.Generic;
using System.Text;
using System.Reflection;
using System.ComponentModel;

namespace BaseCore
{
    public static class EnumExtensions
    {      

        /// <summary>
        /// 获取枚举成员的 Description 描述
        /// </summary>
        public static string GetDescription(this Enum value)
        {
            var field = value.GetType().GetField(value.ToString());

            if (field == null)
                return value.ToString();

            var attribute = field.GetCustomAttribute<DescriptionAttribute>();

            return attribute?.Description ?? value.ToString();
        }

        /// <summary>
        /// 将整数转换为枚举类型（安全转换）
        /// </summary>
        /// <typeparam name="T">枚举类型</typeparam>
        /// <param name="value">要转换的整数值</param>
        /// <param name="defaultValue">转换失败时的默认值</param>
        /// <returns>转换后的枚举值</returns>
        public static T ToEnum<T>(this int value, T defaultValue = default!) where T : Enum
        {
            return Enum.IsDefined(typeof(T), value)
                ? (T)Enum.ToObject(typeof(T), value)
                : defaultValue;
        }

        /// <summary>
        /// 将整数转换为枚举类型（抛出异常版本）
        /// </summary>
        public static T ToEnumOrThrow<T>(this int value) where T : Enum
        {
            if (!Enum.IsDefined(typeof(T), value))
                throw new ArgumentException($"值 {value} 不是有效的枚举值 {typeof(T).Name}");

            return (T)Enum.ToObject(typeof(T), value);
        }

        /// <summary>
        /// 将整数转换为可空枚举类型
        /// </summary>
        public static T? ToNullableEnum<T>(this int value) where T : struct, Enum
        {
            return Enum.IsDefined(typeof(T), value)
                ? (T)Enum.ToObject(typeof(T), value)
                : null;
        }
    }
}
