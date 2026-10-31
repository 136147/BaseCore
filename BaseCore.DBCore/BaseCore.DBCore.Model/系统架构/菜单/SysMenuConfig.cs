using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;

namespace BaseCore.DBCore.Model
{

    /// <summary>
    /// 菜单字段配置表
    /// </summary>
    [SugarTable("SYS_MENU_CONFIG", IsCreateTableFiledSort = true)]
    public class SysMenuConfig : BaseMst
    {

        /// <summary>
        /// 菜单ID
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单ID", IsNullable = false)]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 字段名称
        /// </summary>
        [SugarColumn(ColumnDescription = "字段名称", IsNullable = false)]
        public string FieldName { get; set; }

        /// <summary>
        /// 显示名称
        /// </summary>
        [SugarColumn(ColumnDescription = "显示名称", IsNullable = false)]
        public string DisplayName { get; set; }

        /// <summary>
        /// 字段类型
        /// </summary>
        [SugarColumn(ColumnDescription = "字段类型", IsNullable = false)]
        public string FieldType { get; set; }

        /// <summary>
        /// 是否要求输入
        /// </summary>
        [SugarColumn(ColumnDescription = "是否要求输入", IsNullable = false)]
        public bool IsRequired { get; set; }

        /// <summary>
        /// 是否快捷查询
        /// </summary>
        [SugarColumn(ColumnDescription = "是否快捷查询", IsNullable = false)]
        public bool IsQuickQuery { get; set; }

        /// <summary>
        /// 是否显示
        /// </summary>
        [SugarColumn(ColumnDescription = "是否显示", IsNullable = false)]
        public bool IsVisible { get; set; }

        /// <summary>
        /// 排序
        /// </summary>
        [SugarColumn(ColumnDescription = "排序", IsNullable = false)]
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 列宽（CSS 值，如 "120px"、"15%"，空则自动）
        /// </summary>
        [SugarColumn(ColumnDescription = "列宽", IsNullable = true, Length = 20)]
        public string? ColumnWidth { get; set; }

    }

}
