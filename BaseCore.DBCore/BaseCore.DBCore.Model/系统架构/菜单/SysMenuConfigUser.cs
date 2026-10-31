using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{

    /// <summary>
    /// 用户-菜单配置关系表
    /// </summary>
    [SugarTable("SYS_MENU_CONFIG_USER", IsCreateTableFiledSort = true)]
    public class SysMenuConfigUser : BaseMst
    {

        /// <summary>
        /// 用户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID", IsNullable = false)]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 菜单配置项ID
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单配置项ID", IsNullable = false)]
        public decimal MenuConfigId { get; set; }

        /// <summary>
        /// 菜单ID
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单ID", IsNullable = false)]
        public decimal MenuId { get; set; }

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

    }

}
