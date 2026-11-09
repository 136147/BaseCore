using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 流水号生成日志
    /// </summary>
    [SugarTable("SYS_NUMBER_LOG", IsCreateTableFiledSort = true)]
    public class SysNumberLog : BaseEntity
    {
        /// <summary>
        /// 流水号规则Code
        /// </summary>
        [SugarColumn(ColumnDescription = "流水号规则Code", IsNullable = false, Length = 20)]
        public string RuleCode { get; set; }

        /// <summary>
        /// 生成起始的流水号
        /// </summary>
        [SugarColumn(ColumnDescription = "生成起始的流水号", IsNullable = false, Length = 50)]
        public string StartNumber { get; set; } = string.Empty;

        /// <summary>
        /// 生成结束的流水号
        /// </summary>
        [SugarColumn(ColumnDescription = "生成结束的流水号", IsNullable = false, Length = 50)]
        public string EndNumber { get; set; } = string.Empty;

        /// <summary>
        /// 生成的流水号数量
        /// </summary>
        [SugarColumn(ColumnDescription = "生成的流水号数量", IsNullable = false)]
        public int Nums { get; set; }

    }
}
