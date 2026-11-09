using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 主子表基础类
    /// </summary>
    public class BaseMst : BaseModel
    {
        /// <summary>
        /// 主表ID
        /// </summary>
        [SugarColumn(ColumnDescription = "主表ID")]
        public virtual decimal MstId { get; set; }

    }

    /// <summary>
    /// 继承 BaseMst，增加Code,Name字段，适用于大部分子表
    /// </summary>
    public class BaseMstCode : BaseMst
    {

        /// <summary>
        /// 编码
        /// </summary>
        [SugarColumn(ColumnDescription = "编码", IsNullable = false, Length = 20)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 名称
        /// </summary>
        [SugarColumn(ColumnDescription = "名称", Length = 20, IsNullable = false)]
        public string? Name { get; set; } = string.Empty;

    }

}
