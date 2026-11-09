using SqlSugar;
using System;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户-快捷查询配置表（网格上方的「查询设置」）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SysUserGridPref"/> 是两件事，故意分表：
    /// - 列设置（SYS_USER_GRID_PREF）：管表格本身的列顺序/显隐/列宽/排序，以及表头下那排「搜索行」；
    /// - 查询设置（本表）：管「网格上方」那组快捷查询控件（账号、设备类型、日期范围……）。
    /// 两套东西给用户的入口、保存时机和生效范围都不同，塞在一张表里迟早互相覆盖；
    /// 分表以后任何一个页面都能按 PageKey 存自己那份快捷查询配置。
    /// </remarks>
    [SugarTable("SYS_USER_QUERY_PREF", IsCreateTableFiledSort = true)]
    public class SysUserQueryPref : BaseModel
    {
        /// <summary>
        /// 用户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID", IsNullable = false)]
        public decimal UserId { get; set; }

        /// <summary>
        /// 页面标识（如 UiOnlineUser、SysUser），对应界面上的一个列表页
        /// </summary>
        [SugarColumn(ColumnDescription = "页面标识", Length = 100, IsNullable = false)]
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 快捷查询配置 JSON（{"fields":["account","deviceType"],"visible":true}）
        /// </summary>
        /// <remarks>
        /// 页面自己声明「这个页面有哪些可查的字段」，用户只挑要显示哪几个，所以存启用字段名数组而不是完整定义。
        /// 用可空列：旧库升级时 CodeFirst 追加列不会让存量行违反 NOT NULL。
        /// </remarks>
        [SugarColumn(ColumnDescription = "快捷查询配置JSON", ColumnDataType = "text", IsNullable = true)]
        public string? QueryJson { get; set; }
    }
}
