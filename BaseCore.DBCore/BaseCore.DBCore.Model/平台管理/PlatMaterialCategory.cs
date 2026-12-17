using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台公共数据 · 物料分类（树）
    /// </summary>
    /// <remarks>
    /// 分类按行业隔离：<see cref="IndustryCode"/> 为空表示"所有行业通用"的分类，
    /// 有值表示只在这个行业包里出现。<see cref="BaseMst.MstId"/> 是父分类 ID（0 = 顶级）。
    /// </remarks>
    [SugarTable("PLAT_MATERIAL_CATEGORY", IsCreateTableFiledSort = true)]
    public class PlatMaterialCategory : BaseMst
    {
        /// <summary>
        /// 父分类ID（0 = 顶级）
        /// </summary>
        [SugarColumn(ColumnDescription = "父分类ID")]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 分类编码
        /// </summary>
        [SugarColumn(ColumnDescription = "分类编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 分类名称
        /// </summary>
        [SugarColumn(ColumnDescription = "分类名称", IsNullable = false, Length = 50)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 所属行业编码（空 = 通用）
        /// </summary>
        [SugarColumn(ColumnDescription = "所属行业", IsNullable = true, Length = 50)]
        public string? IndustryCode { get; set; }

        /// <summary>
        /// 说明
        /// </summary>
        [SugarColumn(ColumnDescription = "说明", IsNullable = true, Length = 200)]
        public string? Description { get; set; }

        /// <summary>
        /// 排序号
        /// </summary>
        [SugarColumn(ColumnDescription = "排序号", IsNullable = false)]
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        /// <remarks>
        /// 2026-11-19 补的列：列表页一直有「备注」列、实体却从来没有这个字段，格子里永远是空的，
        /// 新增/编辑弹窗也没地方填。这里补成真正的列（可空 varchar(200)），与物料主数据保持一套口径。
        /// 老库靠 <c>DBInit.cs</c> 的 <c>EnsureNullableVarcharColumn</c> 与 <c>sql/schema/postgresql/0026_*.sql</c> 自愈。
        /// </remarks>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }
    }
}
