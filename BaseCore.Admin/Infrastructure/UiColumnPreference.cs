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
        /// 时间列勾了「快捷查询」后默认预置的时间范围类型（编码见 <see cref="UiDateRange"/>：
        /// <c>today</c>/<c>last7</c>/<c>halfmonth</c>/<c>lastmonth</c>/<c>halfyear</c>/<c>year</c>/<c>month</c>/<c>thisyear</c>/<c>lastyear</c>/<c>firsthalf</c>/<c>secondhalf</c>）。
        /// 为空或 <c>none</c> 表示默认「无」，维持原来不预置条件的行为。
        /// </summary>
        public string? QuickRange { get; set; }

        /// <summary>
        /// 日期/日期时间列的显示格式（.NET 自定义格式串，如 <c>yyyy/MM/dd HH:mm</c>）。
        /// 为空表示用系统默认：<c>kind=date</c> 用 <c>yyyy-MM-dd</c>，<c>kind=datetime</c> 用 <c>yyyy-MM-dd HH:mm:ss</c>。
        /// </summary>
        public string? DateFormat { get; set; }

        /// <summary>
        /// 这一列绑定的流水号规则编码（<c>SYS_NUMBER_RULE.Code</c>，如 <c>SYS_API_TOKEN</c>）。
        /// 非空时，网格「新增」弹窗打开后会自动调 <c>POST /api/SysNumberRule/Generate</c> 取一个号填进该字段；
        /// 编辑时不动原值。同一列可以只绑规则、不显示在列表里（列设置里所有列都能绑）。
        /// </summary>
        public string? NumberRule { get; set; }

        /// <summary>
        /// 是否是用户在列设置里「手动添加」的列（true 表示这一列不在页面声明里，
        /// 按这个标记从实体字段元数据（<c>POST /api/Ui/Fields</c>）里把它装配回来）。
        /// 默认 false：老偏好里没有这个字段，全部视为页面自带列。
        /// </summary>
        public bool Added { get; set; }

        /// <summary>
        /// 这一列「真正拿去做查询/排序的字段」，写法 <c>别名.列名</c>（如 <c>t.Name</c>）或裸列名（如 <c>Name</c>）。
        /// 为空表示用列名本身（单表就是这样）。联表接口的列键是 DTO 属性名（<c>tenantName</c>），
        /// 而条件/排序要的是 SQL 列名（<c>t.Name</c>），这一栏就是两者之间的桥。
        /// 填错不会悄悄失效：服务端按接口声明的别名白名单校验，未声明的别名、不属于该表的列一律 400。
        /// </summary>
        public string? QueryField { get; set; }

        /// <summary>
        /// 该列是不是「联表字段」（接口 SELECT 出来的别名列，实体元数据里没有）。
        /// 页面代码声明的 JoinFields 与用户在列设置里手输的联表字段都记这个标记，
        /// 刷新后按它把列重建回字段清单，避免“加了一次、下次打开又没了”。
        /// </summary>
        public bool Join { get; set; }
    }
}
