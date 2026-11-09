
using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 流水号规则表
    /// </summary>
    [SugarTable("SYS_NUMBER_RULE", IsCreateTableFiledSort = true)]
    public class SysNumberRule : BaseCode
    {

        /// <summary>
        /// 前缀
        /// </summary>
        [SugarColumn(ColumnDescription = "前缀", IsNullable = false, Length = 50)]
        public string? Prefix { get; set; } = string.Empty;

        /// <summary>
        /// 后缀
        /// </summary>
        [SugarColumn(ColumnDescription = "后缀", IsNullable = false, Length = 50)]
        public string? Suffix { get; set; } = string.Empty;

        /// <summary>
        /// 日期格式-yyyyMMdd、yyyyMM、yyyy等
        /// </summary>
        [SugarColumn(ColumnDescription = "日期格式", IsNullable = false, Length = 20)]
        public string? DateFormat{ get; set; } = string.Empty;

        /// <summary>
        /// 流水号位数
        /// </summary>
        [SugarColumn(ColumnDescription = "流水号位数", IsNullable = false)]
        public int SequenceDigit { get; set; } = 6;

        /// <summary>
        /// 起始流水数字
        /// </summary>
        [SugarColumn(ColumnDescription = "起始流水数字", IsNullable = false)]
        public int StartSequence { get; set; } = 1;

        /// <summary>
        /// 重置类型
        /// </summary>
        [SugarColumn(ColumnDescription = "重置类型", IsNullable = false)]
        public ResetTypeEnum ResetType { get; set; } = ResetTypeEnum.None;

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "描述", IsNullable = false)]
        public string? Description { get; set; } = string.Empty;

        /// <summary>
        /// 最后一个流水号，用于记录当前流水号的值，配合重置类型进行重置和续增
        /// </summary>
        [SugarColumn(ColumnDescription = "最后一个流水号", IsNullable = false)]
        public string LastNumber { get; set; } = string.Empty;

        /// <summary>
        /// 当前流水
        /// </summary>
        [SugarColumn(ColumnDescription = "当前流水", IsNullable = false)]
        public int NowSeq { get; set; }

    }

    /// <summary>
    /// 重置类型枚举
    /// </summary>
    public enum ResetTypeEnum
    {
        /// <summary>
        /// 不重置
        /// </summary>
        [Description("不重置")]
        None = 0,      // 不重置

        /// <summary>
        /// 每日重置
        /// </summary>
        [Description("每日重置")]
        Daily = 1,     // 每日重置

        /// <summary>
        /// 每月重置
        /// </summary>
        [Description("每月重置")]
        Monthly = 2,   // 每月重置

        /// <summary>
        /// 每年重置
        /// </summary>
        [Description("每年重置")]
        Yearly = 3     // 每年重置
    }

}
