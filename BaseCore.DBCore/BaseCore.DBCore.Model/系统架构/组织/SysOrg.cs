using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 组织架构信息，树结构
    /// </summary>
    [SugarTable("SYS_ORG", IsCreateTableFiledSort = true)]
    public class SysOrg : BaseMstCode
    {
        /// <summary>
        /// 上级组织ID
        /// </summary>
        public override decimal MstId { get; set; }

        /// <summary>
        /// 组织深度
        /// </summary>
        [SugarColumn(ColumnDescription = "组织深度", IsNullable = false, Length = 10)]
        public decimal OrgLevel { get; set; } = 1;

        /// <summary>
        /// 组织路径-如：/1/3/5，表示该组织在树中的位置，方便查询和展示
        /// </summary>
        [SugarColumn(ColumnDescription = "组织路径", IsNullable = false, Length = 200)]
        public string? OrgPath { get; set; } = string.Empty;

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "描述", Length = 20, IsNullable = true)]
        public string? Description { get; set; }

        /// <summary>
        /// 子级集合：配置一对多关系，并指定外键字段
        /// </summary>
        [Navigate(NavigateType.OneToMany, nameof(MstId))]
        [JsonIgnore]
        public List<SysOrg> Children { get; set; }

        /// <summary>
        /// 父级实体：配置一对一
        /// </summary>
        [Navigate(NavigateType.OneToOne, nameof(MstId))]
        [JsonIgnore]
        public SysOrg Parent { get; set; }

    }
}
