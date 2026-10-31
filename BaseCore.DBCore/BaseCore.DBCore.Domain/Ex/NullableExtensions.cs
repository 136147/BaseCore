using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    public static class NullableExtensions
    {
        public static T EnsureNotNull<T>(this T? value, string? paramName = null) where T : class
        {
            return value ?? throw new ArgumentNullException(paramName ?? nameof(value));
        }

        // 值类型版本
        public static T EnsureNotNull<T>(this T? value, string? paramName = null) where T : struct
        {
            return value ?? throw new ArgumentNullException(paramName ?? nameof(value));
        }
    }
}
