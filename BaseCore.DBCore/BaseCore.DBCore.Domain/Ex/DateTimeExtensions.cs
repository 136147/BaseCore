using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// DateTime 扩展方法类
    /// </summary>
    public static class DateTimeExtensions
    {
        /// <summary>
        /// 常用日期时间格式枚举
        /// </summary>
        public enum DateTimeFormatType
        {
            /// <summary>yyyy-MM-dd</summary>
            DateOnly,
            /// <summary>HH:mm:ss</summary>
            TimeOnly,
            /// <summary>yyyy-MM-dd HH:mm:ss</summary>
            DateTime,
            /// <summary>yyyy-MM-dd HH:mm:ss.fff</summary>
            DateTimeMillis,
            /// <summary>yyyy年MM月dd日</summary>
            ChineseDate,
            /// <summary>yyyy年MM月dd日 HH时mm分ss秒</summary>
            ChineseDateTime,
            /// <summary>MM/dd/yyyy</summary>
            USDate,
            /// <summary>dd/MM/yyyy</summary>
            EUDate,
            /// <summary>yyyyMMdd</summary>
            CompactDate,
            /// <summary>yyyyMMddHHmmss</summary>
            CompactDateTime,
            /// <summary>yyyy-MM-dd HH:mm:ss.ffffff</summary>
            PreciseDateTime,
            /// <summary>ddd, dd MMM yyyy HH:mm:ss GMT</summary>
            Rfc1123,
            /// <summary>yyyy-MM-ddTHH:mm:ss.fffZ</summary>
            Iso8601Utc,
            /// <summary>yyyy-MM-ddTHH:mm:ss</summary>
            Iso8601Local
        }

        /// <summary>
        /// 使用预定义格式将 DateTime 转换为字符串
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <param name="formatType">预定义格式类型</param>
        /// <param name="cultureInfo">区域信息（默认为当前区域）</param>
        /// <returns>格式化后的日期时间字符串</returns>
        public static string ToDString(this DateTime dateTime, DateTimeFormatType formatType = DateTimeFormatType.DateTime, CultureInfo? cultureInfo = null)
        {
            cultureInfo ??= CultureInfo.CurrentCulture;

            string format = formatType switch
            {
                DateTimeFormatType.DateOnly => "yyyy-MM-dd",
                DateTimeFormatType.TimeOnly => "HH:mm:ss",
                DateTimeFormatType.DateTime => "yyyy-MM-dd HH:mm:ss",
                DateTimeFormatType.DateTimeMillis => "yyyy-MM-dd HH:mm:ss.fff",
                DateTimeFormatType.ChineseDate => "yyyy年MM月dd日",
                DateTimeFormatType.ChineseDateTime => "yyyy年MM月dd日 HH时mm分ss秒",
                DateTimeFormatType.USDate => "MM/dd/yyyy",
                DateTimeFormatType.EUDate => "dd/MM/yyyy",
                DateTimeFormatType.CompactDate => "yyyyMMdd",
                DateTimeFormatType.CompactDateTime => "yyyyMMddHHmmss",
                DateTimeFormatType.PreciseDateTime => "yyyy-MM-dd HH:mm:ss.ffffff",
                DateTimeFormatType.Rfc1123 => "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
                DateTimeFormatType.Iso8601Utc => "yyyy-MM-ddTHH:mm:ss.fffZ",
                DateTimeFormatType.Iso8601Local => "yyyy-MM-ddTHH:mm:ss",
                _ => "yyyy-MM-dd HH:mm:ss"
            };

            if (formatType == DateTimeFormatType.Rfc1123)
            {
                return dateTime.ToUniversalTime().ToString(format, CultureInfo.InvariantCulture);
            }

            if (formatType == DateTimeFormatType.Iso8601Utc)
            {
                return dateTime.ToUniversalTime().ToString(format, CultureInfo.InvariantCulture);
            }

            return dateTime.ToString(format, cultureInfo);
        }

        /// <summary>
        /// 使用自定义格式字符串格式化 DateTime
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <param name="format">自定义格式字符串</param>
        /// <param name="cultureInfo">区域信息（默认为当前区域）</param>
        /// <returns>格式化后的日期时间字符串</returns>
        public static string ToString(this DateTime dateTime, string format, CultureInfo? cultureInfo = null)
        {
            if (string.IsNullOrEmpty(format))
                return dateTime.ToString(cultureInfo ?? CultureInfo.CurrentCulture);

            cultureInfo ??= CultureInfo.CurrentCulture;
            return dateTime.ToString(format, cultureInfo);
        }

        /// <summary>
        /// 转换为友好的相对时间描述（例如："2分钟前"、"3小时前"）
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <param name="culture">区域信息</param>
        /// <returns>友好时间描述</returns>
        public static string ToFriendlyRelativeTime(this DateTime dateTime, CultureInfo? culture = null)
        {
            culture ??= CultureInfo.CurrentCulture;
            var timeSpan = DateTime.Now - dateTime;

            if (timeSpan.TotalSeconds < 60)
                return string.Format(culture, "{0}秒前", (int)timeSpan.TotalSeconds);

            if (timeSpan.TotalMinutes < 60)
                return string.Format(culture, "{0}分钟前", (int)timeSpan.TotalMinutes);

            if (timeSpan.TotalHours < 24)
                return string.Format(culture, "{0}小时前", (int)timeSpan.TotalHours);

            if (timeSpan.TotalDays < 7)
                return string.Format(culture, "{0}天前", (int)timeSpan.TotalDays);

            if (timeSpan.TotalDays < 30)
                return string.Format(culture, "{0}周前", (int)(timeSpan.TotalDays / 7));

            if (timeSpan.TotalDays < 365)
                return string.Format(culture, "{0}个月前", (int)(timeSpan.TotalDays / 30));

            return string.Format(culture, "{0}年前", (int)(timeSpan.TotalDays / 365));
        }

        /// <summary>
        /// 转换为只有日期部分的字符串（yyyy-MM-dd）
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <returns>日期字符串</returns>
        public static string ToDateString(this DateTime dateTime)
        {
            return dateTime.ToString("yyyy-MM-dd");
        }

        /// <summary>
        /// 转换为只有时间部分的字符串（HH:mm:ss）
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <returns>时间字符串</returns>
        public static string ToTimeString(this DateTime dateTime)
        {
            return dateTime.ToString("HH:mm:ss");
        }

        /// <summary>
        /// 转换为完整日期时间字符串（yyyy-MM-dd HH:mm:ss）
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <returns>完整日期时间字符串</returns>
        public static string ToFullString(this DateTime dateTime)
        {
            return dateTime.ToString("yyyy-MM-dd HH:mm:ss");
        }

        /// <summary>
        /// 转换为自定义格式字符串
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <param name="includeMilliseconds">是否包含毫秒</param>
        /// <param name="use24HourFormat">是否使用24小时制</param>
        /// <returns>格式化后的日期时间字符串</returns>
        public static string ToCustomString(this DateTime dateTime, bool includeMilliseconds = false, bool use24HourFormat = true)
        {
            string hourFormat = use24HourFormat ? "HH" : "hh";
            string format = $"yyyy-MM-dd {hourFormat}:mm:ss";

            if (includeMilliseconds)
                format += ".fff";

            if (!use24HourFormat)
                format += " tt";

            return dateTime.ToString(format);
        }

        /// <summary>
        /// 使用字典格式映射转换 DateTime
        /// </summary>
        /// <param name="dateTime">要格式化的 DateTime</param>
        /// <param name="formatMap">格式映射字典（键为输出标识，值为格式字符串）</param>
        /// <param name="key">要使用的格式键</param>
        /// <param name="cultureInfo">区域信息</param>
        /// <returns>格式化后的日期时间字符串</returns>
        public static string ToStringFromMap(this DateTime dateTime, Dictionary<string, string> formatMap, string key, CultureInfo? cultureInfo = null)
        {
            if (formatMap == null || !formatMap.ContainsKey(key))
                return dateTime.ToString(cultureInfo ?? CultureInfo.CurrentCulture);

            cultureInfo ??= CultureInfo.CurrentCulture;
            return dateTime.ToString(formatMap[key], cultureInfo);
        }
    }
}
