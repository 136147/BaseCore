using System.Globalization;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 时间列/报表参数的「相对时间范围」预设：查询当天、近 7 天、半个月、近一个月、近半年、近一年、某月，
    /// 以及按自然年/自然半年的「今年」「去年」「上半年」「下半年」。
    /// </summary>
    /// <remarks>
    /// 两处共用这一份口径，避免网格列设置的快捷查询与报表参数各写一套算法：
    /// <list type="bullet">
    /// <item>表格列设置：日期列的「快捷查询」勾上后选一个范围类型（默认「无」），快捷查询条按它预置条件；</item>
    /// <item>报表参数：<c>ReportParamDef.QuickRange</c> 指定默认范围（默认近 7 天），参数卡按它填起止日期。</item>
    /// </list>
    /// 区间口径统一为「含首含尾的日期」，由调用方决定怎么拼成条件（网格是半开区间 [start, end+1day)）。
    /// </remarks>
    public static class UiDateRange
    {
        /// <summary>不预置范围</summary>
        public const string None = "none";

        /// <summary>查询当天</summary>
        public const string Today = "today";

        /// <summary>近 7 天</summary>
        public const string Last7 = "last7";

        /// <summary>半个月（近 15 天）</summary>
        public const string HalfMonth = "halfmonth";

        /// <summary>近一个月（近 30 天）</summary>
        public const string LastMonth = "lastmonth";

        /// <summary>某个月份（需要额外的月份选择）</summary>
        public const string Month = "month";

        /// <summary>近半年（今天往前推 6 个月）</summary>
        public const string HalfYear = "halfyear";

        /// <summary>近一年（今天往前推 1 年）</summary>
        public const string Year = "year";

        /// <summary>今年（本年 1 月 1 日 → 今天）</summary>
        public const string ThisYear = "thisyear";

        /// <summary>去年（去年 1 月 1 日 → 去年 12 月 31 日）</summary>
        public const string LastYear = "lastyear";

        /// <summary>上半年（本年 1 月 1 日 → 6 月 30 日）</summary>
        public const string FirstHalf = "firsthalf";

        /// <summary>下半年（本年 7 月 1 日 → 12 月 31 日）</summary>
        public const string SecondHalf = "secondhalf";

        /// <summary>下拉候选（值 → 文案），顺序就是界面上的顺序</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> Options = new List<KeyValuePair<string, string>>
        {
            new(None, "无"),
            new(Today, "查询当天"),
            new(Last7, "近 7 天"),
            new(HalfMonth, "半个月"),
            new(LastMonth, "近一个月"),
            new(HalfYear, "近半年"),
            new(Year, "近一年"),
            new(Month, "某月"),
            new(ThisYear, "今年"),
            new(LastYear, "去年"),
            new(FirstHalf, "上半年"),
            new(SecondHalf, "下半年")
        };

        /// <summary>规整外部传入的编码：不认识的一律当「无」</summary>
        public static string Normalize(string? code)
        {
            var value = (code ?? string.Empty).Trim().ToLowerInvariant();
            return Options.Any(x => x.Key == value) ? value : None;
        }

        /// <summary>这个范围是不是「多天」（选它就该把日期列切成范围查询）</summary>
        public static bool IsMultiDay(string? code)
            => Normalize(code) is Last7 or HalfMonth or LastMonth or HalfYear or Year or ThisYear or LastYear or FirstHalf or SecondHalf;

        /// <summary>显示文案</summary>
        public static string LabelOf(string? code)
        {
            var value = Normalize(code);
            return Options.FirstOrDefault(x => x.Key == value).Value ?? "无";
        }

        /// <summary>
        /// 计算起止日期（<c>yyyy-MM-dd</c>，含首含尾）。「无」返回两个空串。
        /// </summary>
        /// <param name="code">范围编码</param>
        /// <param name="today">今天（便于测试注入）</param>
        /// <param name="month">「某月」用的月份，写法 <c>yyyy-MM</c>；为空表示当月</param>
        public static (string From, string To) Resolve(string? code, DateTime today, string? month = null)
        {
            var day = today.Date;
            switch (Normalize(code))
            {
                case Today:
                    return (Day(day), Day(day));
                case Last7:
                    return (Day(day.AddDays(-6)), Day(day));
                case HalfMonth:
                    return (Day(day.AddDays(-14)), Day(day));
                case LastMonth:
                    return (Day(day.AddDays(-29)), Day(day));
                case Month:
                    var first = FirstDayOfMonth(month, day);
                    return (Day(first), Day(first.AddMonths(1).AddDays(-1)));
                case HalfYear:
                    return (Day(day.AddMonths(-6).AddDays(1)), Day(day));
                case Year:
                    return (Day(day.AddYears(-1).AddDays(1)), Day(day));
                // 今年：本年 1 月 1 日到今天（和「近一年」不同，起点对齐自然年）
                case ThisYear:
                    return (Day(new DateTime(day.Year, 1, 1)), Day(day));
                // 去年：完整的一个自然年
                case LastYear:
                    return (Day(new DateTime(day.Year - 1, 1, 1)), Day(new DateTime(day.Year - 1, 12, 31)));
                // 上半年 / 下半年：本年的两个自然半年（下半年会包含今天之后的日期，报表里查不到数据是正常的）
                case FirstHalf:
                    return (Day(new DateTime(day.Year, 1, 1)), Day(new DateTime(day.Year, 6, 30)));
                case SecondHalf:
                    return (Day(new DateTime(day.Year, 7, 1)), Day(new DateTime(day.Year, 12, 31)));
                default:
                    return (string.Empty, string.Empty);
            }
        }

        /// <summary>把 <c>yyyy-MM</c> 解析成当月 1 号；解析不出来就用 <paramref name="fallback"/> 所在月</summary>
        public static DateTime FirstDayOfMonth(string? month, DateTime fallback)
        {
            if (!string.IsNullOrWhiteSpace(month)
                && DateTime.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return parsed.Date;
            }

            return new DateTime(fallback.Year, fallback.Month, 1);
        }

        private static string Day(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
