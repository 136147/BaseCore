namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 用户对某个页面表格的列偏好：显隐、顺序、列宽、列显示名称。
    /// </summary>
    /// <remarks>
    /// 以 JSON 形式存放在 SYS_USER_GRID_PREF 的 ColumnsJson 列里：
    /// 列是页面按实体动态渲染出来的，字段本身没有配置项记录，做不成关系表。
    /// 新增属性对旧数据向后兼容（缺字段时按默认值反序列化）。
    /// </remarks>
    public sealed class UiColumnPreference
    {
        /// <summary>列名（camelCase 属性名）</summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>是否显示</summary>
        public bool Visible { get; set; } = true;

        /// <summary>顺序（升序）</summary>
        public int Order { get; set; }

        /// <summary>列宽（像素；0 表示自动）</summary>
        public int Width { get; set; }

        /// <summary>用户自定义的列显示名称（空表示用页面声明的默认标题）</summary>
        public string? Title { get; set; }

        /// <summary>
        /// 该列是否参与表头下的「查询行」（false 表示这一列不给查询框）。
        /// 默认 true：老用户偏好里没有这个字段，反序列化后仍按“显示”处理。
        /// </summary>
        public bool Filter { get; set; } = true;

        /// <summary>
        /// 时间列的查询方式：<c>date</c> = 按单个日期（当天），<c>range</c> = 按日期范围（起止两个输入框）。
        /// 为空表示按默认的“单个日期”处理，兼容没有这个字段的老偏好。
        /// </summary>
        public string? DateMode { get; set; }

        /// <summary>
        /// 「日期+时间」列的显示格式（.NET 自定义格式串，如 <c>yyyy/MM/dd HH:mm</c>）。
        /// 为空表示用系统默认（<c>yyyy-MM-dd HH:mm:ss</c>）；只有 <c>kind=datetime</c> 的列才用得上这个字段。
        /// </summary>
        public string? DateFormat { get; set; }

        /// <summary>
        /// 是否是用户在列设置里「手动添加」的列（true 表示这一列不在页面声明里，
        /// 按这个标记从实体字段元数据（<c>POST /api/Ui/Fields</c>）里把它装配回来）。
        /// 默认 false：老偏好里没有这个字段，全部视为页面自带列。
        /// </summary>
        public bool Added { get; set; }
    }
}
