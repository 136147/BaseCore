using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台公共数据 · 物料主数据
    /// </summary>
    /// <remarks>
    /// 跨行业的一份主表：只放各行业都要用的"强字段"（编码/名称/规格/单位/等级/分类/行业），
    /// 各行业特有的属性（如中药材的性味归经、电子元件的封装/容差）走
    /// <see cref="PlatMaterialAttr"/> 定义 + <see cref="PlatMaterialAttrValue"/> 取值，不在这里加列。
    /// <para>
    /// 2026-11-19 删掉两列：「品牌 / 厂商」与「条码」。理由是它们不属于"物料本身"：
    /// 一个物料可以由多家供应商/厂家供货（品牌是"供应商-物料"关系上的属性），
    /// 同一个物料也会有多个条码（箱码/袋码/批号码）。一物料一条码/一家厂的建模会逼着人把同一物料重复建几遍。
    /// 换成「物料等级」（A/B/C 分类），这是主数据里稳定、可枚举、并且直接指导管控强度的维度。
    /// </para>
    /// <para>
    /// 全局行：<c>TenantId</c> 恒为空串，平台维护一份、所有租户可读。
    /// 编码在"同一归属 + 同编码"上唯一（唯一索引 <c>index_PLAT_MATERIAL_Code</c>）。
    /// </para>
    /// </remarks>
    [SugarIndex("index_{table}_Code",
        new[] { nameof(PlatMaterial.TenantId), nameof(PlatMaterial.Code) },
        new[] { OrderByType.Asc, OrderByType.Asc },
        isUnique: true)]
    [SugarTable("PLAT_MATERIAL", IsCreateTableFiledSort = true)]
    public class PlatMaterial : BaseModel
    {
        /// <summary>
        /// 物料编码
        /// </summary>
        [SugarColumn(ColumnDescription = "物料编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 物料名称
        /// </summary>
        [SugarColumn(ColumnDescription = "物料名称", IsNullable = false, Length = 100)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 规格型号（中药材可放炮制规格，如"饮片"）
        /// </summary>
        [SugarColumn(ColumnDescription = "规格型号", IsNullable = true, Length = 100)]
        public string? Spec { get; set; }

        /// <summary>
        /// 所属行业编码（对应 <see cref="PlatMaterialIndustry.Code"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "所属行业", IsNullable = true, Length = 50)]
        public string? IndustryCode { get; set; }

        /// <summary>
        /// 物料分类ID（对应 <see cref="PlatMaterialCategory.Id"/>，0 = 未分类）
        /// </summary>
        [SugarColumn(ColumnDescription = "物料分类", IsNullable = false)]
        public decimal CategoryId { get; set; }

        /// <summary>
        /// 计量单位（如 个 / 千克 / 克）
        /// </summary>
        [SugarColumn(ColumnDescription = "计量单位", IsNullable = true, Length = 20)]
        public string? Unit { get; set; }

        /// <summary>
        /// 物料等级（ABC 分类，见 <see cref="MaterialGradeEnum"/>）
        /// </summary>
        /// <remarks>
        /// 旧字段 "品牌 / 厂商" 与 "条码" 已删除（2026-11-19）：
        /// 一个物料可能由多家供应商/厂家供货，品牌是"供应商-物料"关系上的属性，不是物料本身的属性；
        /// 条码同理，同一个物料会有多个条码（箱码/袋码/批号码），一物料一条码的建模会逼着人重复建物料。
        /// 等级用 A/B/C 分类：按占用资金/紧缺程度区分管控强度，是主数据里真正稳定、可枚举的维度。
        /// </remarks>
        [SugarColumn(ColumnDescription = "物料等级", IsNullable = false)]
        public MaterialGradeEnum Grade { get; set; } = MaterialGradeEnum.None;

        /// <summary>
        /// 说明
        /// </summary>
        [SugarColumn(ColumnDescription = "说明", IsNullable = true, Length = 500)]
        public string? Description { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }
    }
}
