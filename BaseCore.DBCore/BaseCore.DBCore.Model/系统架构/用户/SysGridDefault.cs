using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 页面-表格默认列配置表（按租户 + 页面一条，由管理员维护）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SysUserGridPref"/> 的分工：
    /// <para>· 用户在列设置里调整的是「自己的偏好」，存在 SYS_USER_GRID_PREF；</para>
    /// <para>· 管理员点「设为默认」把当前列设置存到这里，成为<b>其他用户</b>的默认值；</para>
    /// <para>· 用户点「恢复默认」清掉自己的偏好，于是重新跟随这条默认（管理员之后再改默认，他们也会跟着变）。</para>
    /// 不建唯一索引：CodeFirst 升级时给存量表加唯一索引容易撞旧数据，查询用「取第一条」的写法兜住。
    /// </remarks>
    [SugarTable("SYS_GRID_DEFAULT", IsCreateTableFiledSort = true)]
    public class SysGridDefault : BaseModel
    {
        /// <summary>
        /// 页面标识（控制器名，如 SysUser；与用户偏好同一个 PrefKey）
        /// </summary>
        [SugarColumn(ColumnDescription = "页面标识", Length = 100, IsNullable = false)]
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 列配置 JSON（结构与 SYS_USER_GRID_PREF.ColumnsJson 完全一致）
        /// </summary>
        [SugarColumn(ColumnDescription = "列配置JSON", ColumnDataType = "text", IsNullable = true)]
        public string? ColumnsJson { get; set; }

        /// <summary>
        /// 默认排序列
        /// </summary>
        [SugarColumn(ColumnDescription = "默认排序列", Length = 100, IsNullable = true)]
        public string? SortField { get; set; }

        /// <summary>
        /// 默认是否降序
        /// </summary>
        [SugarColumn(ColumnDescription = "默认是否降序", IsNullable = false)]
        public bool SortDesc { get; set; }

        /// <summary>
        /// 是否显示表头下的「查询行」（null 表示没设过，按默认显示处理）
        /// </summary>
        [SugarColumn(ColumnDescription = "显示查询行", IsNullable = true)]
        public bool? ShowFilterRow { get; set; }
    }
}
