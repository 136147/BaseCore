using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台公共数据 · 物料属性定义（即"物料扩展"字段模板）
    /// </summary>
    /// <remarks>
    /// 行业差异全部收敛到这张表：给某个行业（可选再限定到某个分类）定义若干属性，
    /// 物料上再用 <see cref="PlatMaterialAttrValue"/> 存取值。
    /// 这样电子装配与医药共用一张 <see cref="PlatMaterial"/>，加行业不需要改表结构。
    /// <para>
    /// 全局行：<c>TenantId</c> 恒为空串。
    /// </para>
    /// </remarks>
    [SugarIndex("index_{table}_Code",
        new[] { nameof(PlatMaterialAttr.TenantId), nameof(PlatMaterialAttr.Code) },
        new[] { OrderByType.Asc, OrderByType.Asc },
        isUnique: true)]
    [SugarTable("PLAT_MATERIAL_ATTR", IsCreateTableFiledSort = true)]
    public class PlatMaterialAttr : BaseModel
    {
        /// <summary>
        /// 属性编码（入库键，如 nature / flavor / power）
        /// </summary>
        [SugarColumn(ColumnDescription = "属性编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 属性名称（界面显示，如 "药性"）
        /// </summary>
        [SugarColumn(ColumnDescription = "属性名称", IsNullable = false, Length = 50)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 所属行业编码（空 = 所有行业通用）
        /// </summary>
        [SugarColumn(ColumnDescription = "所属行业", IsNullable = true, Length = 50)]
        public string? IndustryCode { get; set; }

        /// <summary>
        /// 适用分类ID（0 = 该行业全部物料）
        /// </summary>
        [SugarColumn(ColumnDescription = "适用分类", IsNullable = false)]
        public decimal CategoryId { get; set; }

        /// <summary>
        /// 数据类型：text / number / date / bool / select
        /// </summary>
        [SugarColumn(ColumnDescription = "数据类型", IsNullable = false, Length = 20)]
        public string? DataType { get; set; } = "text";

        /// <summary>
        /// 候选值（select 用，逗号分隔，如 "温,热,寒,凉,平"）
        /// </summary>
        [SugarColumn(ColumnDescription = "候选值", IsNullable = true, Length = 500)]
        public string? Options { get; set; }

        /// <summary>
        /// 单位（如 g、mm）
        /// </summary>
        [SugarColumn(ColumnDescription = "单位", IsNullable = true, Length = 20)]
        public string? Unit { get; set; }

        /// <summary>
        /// 是否必填
        /// </summary>
        [SugarColumn(ColumnDescription = "是否必填", IsNullable = false)]
        public bool IsRequired { get; set; }

        /// <summary>
        /// 排序号
        /// </summary>
        [SugarColumn(ColumnDescription = "排序号", IsNullable = false)]
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 说明
        /// </summary>
        [SugarColumn(ColumnDescription = "说明", IsNullable = true, Length = 200)]
        public string? Description { get; set; }
    }
}
