using SqlSugar;
using System;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户-表格界面偏好表
    /// </summary>
    /// <remarks>
    /// 一个用户在一个页面上一条记录：记录列顺序/列显隐/列宽，以及默认排序列。
    /// 单独建表而不是复用 SYS_MENU_CONFIG_USER：后者跟着“菜单配置项”走（要先有 SysMenuConfig 行），
    /// 而表格列是按页面动态渲染的，字段本身没有配置项记录。
    /// </remarks>
    [SugarTable("SYS_USER_GRID_PREF", IsCreateTableFiledSort = true)]
    public class SysUserGridPref : BaseModel
    {
        /// <summary>
        /// 用户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID", IsNullable = false)]
        public decimal UserId { get; set; }

        /// <summary>
        /// 页面标识（控制器名，如 SysUser）
        /// </summary>
        [SugarColumn(ColumnDescription = "页面标识", Length = 100, IsNullable = false)]
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 列配置 JSON（[{"field":"userCode","visible":true,"order":0,"width":160}]）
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
        /// 每页条数（null / 0 表示没设过，按页面默认值走）
        /// </summary>
        /// <remarks>
        /// 故意声明成可空列：旧库升级时 CodeFirst 会执行
        /// ALTER TABLE ... ADD COLUMN "pagesize" int4 NOT NULL，
        /// 存量行没有值，PostgreSQL 会直接报 23502（column contains null values）。
        /// 可空列加得进去，读写时把 null 当成“未设置”即可。
        /// </remarks>
        [SugarColumn(ColumnDescription = "每页条数", IsNullable = true)]
        public int? PageSize { get; set; }

        /// <summary>
        /// 是否显示表头下的「查询行」（null 表示没设过，按页面默认值 true 走）
        /// </summary>
        /// <remarks>
        /// 与 <see cref="PageSize"/> 同理用可空列：旧库升级时加非空列会让存量行违反 NOT NULL。
        /// </remarks>
        [SugarColumn(ColumnDescription = "显示查询行", IsNullable = true)]
        public bool? ShowFilterRow { get; set; }
    }
}
