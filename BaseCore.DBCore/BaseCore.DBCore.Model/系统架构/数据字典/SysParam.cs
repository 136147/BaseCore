using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 数据字典
    /// </summary>
    [SugarTable("SYS_PARAM", IsCreateTableFiledSort = true)]
    public class SysParam : BaseMstCode
    {

        /// <summary>
        /// 值
        /// </summary>
        [SugarColumn(ColumnDescription = "角色名称", IsNullable = false, Length = 100)]
        public string? Value { get; set; } = string.Empty;

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "描述", IsNullable = true, Length = 200)]
        public string? Description { get; set; }

    }
}
