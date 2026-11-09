using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 系统配置
    /// </summary>
    [SugarTable("SYS_CONFIG", IsCreateTableFiledSort = true)]
    public class SysConfig : BaseCode
    {
        /// <summary>
        /// 值
        /// </summary>
        [SugarColumn(ColumnDescription = "值", IsNullable = false, Length = 100)]
        public string? Value { get; set; } = string.Empty;

    }
}
