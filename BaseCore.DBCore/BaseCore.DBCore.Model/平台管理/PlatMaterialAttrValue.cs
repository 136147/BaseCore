using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台公共数据 · 物料属性值（一行 = 一个物料的一个属性）
    /// </summary>
    /// <remarks>
    /// 值按类型分列存放（文本/数字/日期/布尔），不做"全部塞字符串"：
    /// 数字列能直接比较和聚合，报表按剂量区间筛药材时才不用把字符串转来转去。
    /// <see cref="AttrId"/> 指向 <see cref="PlatMaterialAttr"/>，同一物料同一属性只允许一行。
    /// <para>
    /// 全局行：<c>TenantId</c> 恒为空串。
    /// </para>
    /// </remarks>
    [SugarIndex("index_{table}_MaterialAttr",
        new[] { nameof(PlatMaterialAttrValue.MaterialId), nameof(PlatMaterialAttrValue.AttrId) },
        new[] { OrderByType.Asc, OrderByType.Asc },
        isUnique: true)]
    [SugarTable("PLAT_MATERIAL_ATTR_VALUE", IsCreateTableFiledSort = true)]
    public class PlatMaterialAttrValue : BaseModel
    {
        /// <summary>
        /// 物料ID（<see cref="PlatMaterial.Id"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "物料ID", IsNullable = false)]
        public decimal MaterialId { get; set; }

        /// <summary>
        /// 属性ID（<see cref="PlatMaterialAttr.Id"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "属性ID", IsNullable = false)]
        public decimal AttrId { get; set; }

        /// <summary>
        /// 文本值（DataType = text / select）
        /// </summary>
        [SugarColumn(ColumnDescription = "文本值", IsNullable = true, Length = 500)]
        public string? ValueText { get; set; }

        /// <summary>
        /// 数字值（DataType = number）
        /// </summary>
        [SugarColumn(ColumnDescription = "数字值", IsNullable = true)]
        public decimal? ValueNumber { get; set; }

        /// <summary>
        /// 日期值（DataType = date）
        /// </summary>
        [SugarColumn(ColumnDescription = "日期值", IsNullable = true)]
        public DateTime? ValueDate { get; set; }

        /// <summary>
        /// 布尔值（DataType = bool）
        /// </summary>
        [SugarColumn(ColumnDescription = "布尔值", IsNullable = true)]
        public bool? ValueBool { get; set; }
    }
}
