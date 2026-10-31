using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 表格表
    /// </summary>
    [SugarTable("SYS_TABLE", IsCreateTableFiledSort = true)]
    public class SysTable : BaseMstCode
    {
        /// <summary>
        /// 菜单ID，关联SYS_MENU表的ID字段
        /// </summary>
        public override decimal MstId { get => base.MstId; set => base.MstId = value; }

        /// <summary>
        /// 字段类型，如：TEXT、NUMBER、DATE等
        /// </summary>
        [SugarColumn(ColumnDescription = "字段类型", IsNullable = false, Length = 20)]
        public string Type { get; set; }

        /// <summary>
        /// 格式化字符串，如：日期格式"yyyy-MM-dd"，数字格式"0.00"等
        /// </summary>
        [SugarColumn(ColumnDescription = "格式化字符串", IsNullable = false, Length = 50)]
        public string Format { get; set; } = "yyyy-MM-dd";

        /// <summary>
        /// 排序
        /// </summary>
        [SugarColumn(ColumnDescription = "排序", IsNullable = false)]
        public int OrderNo { get; set; }

        /// <summary>
        /// 是否显示
        /// </summary>
        [SugarColumn(ColumnDescription = "是否显示", IsNullable = false)]
        public bool IsVisible { get; set; } = true;

    }
}
