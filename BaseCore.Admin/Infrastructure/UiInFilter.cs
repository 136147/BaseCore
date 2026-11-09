namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 「值属于某个集合」的固定筛选条件：放进 <c>EntityCrud.FixedFilters</c> 的某一列，
    /// 列表请求会变成 <c>IN (...)</c>，导出会变成 <c>列=in:1,2,3</c>。
    /// </summary>
    /// <remarks>
    /// 典型场景：数据字典左侧选中「顶级类型」时，右侧要列出所有下级类型（不止一级）的字典项，
    /// 单个等值条件表达不了，只能给一个 id 集合。
    /// 之所以包一层类型而不是直接放宽 <c>FixedFilters</c> 的值类型：等值条件要按「0 / -1 视为不筛选」
    /// 处理、要参与表单默认值回填，集合条件这两件事都不适用，用独立类型才能区分开。
    /// </remarks>
    public sealed class UiInFilter
    {
        /// <summary>集合里的值（已转成字符串，按界面传参习惯）</summary>
        public IReadOnlyList<string> Values { get; }

        /// <summary>集合是否为空（空集合表示“一条都不匹配”）</summary>
        public bool IsEmpty => Values.Count == 0;

        public UiInFilter(IEnumerable<object?> values)
        {
            var list = new List<string>();
            foreach (var value in values ?? Enumerable.Empty<object?>())
            {
                var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    list.Add(text.Trim());
                }
            }

            Values = list;
        }

        /// <summary>逗号拼接（列表请求的 IN 值、导出串、加载指纹都用它）</summary>
        public override string ToString() => string.Join(",", Values);
    }
}
