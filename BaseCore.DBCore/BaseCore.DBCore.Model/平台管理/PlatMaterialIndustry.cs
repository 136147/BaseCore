using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台公共数据 · 行业包
    /// </summary>
    /// <remarks>
    /// 「公共数据」模块的第一层：一个行业包下面挂自己的物料分类、物料字段（属性定义）与物料。
    /// 电子装配行业=基础物料信息，医药行业=药物信息，后续再加的行业只增数据行、不改表结构。
    /// <para>
    /// 本表与公共数据的其它表一样是<b>全局行</b>：归属列 <c>TenantId</c> 一律写空串，
    /// 平台只维护一份，所有租户按表直接读（租户过滤条件放行空串行），不做每租户拷贝。
    /// </para>
    /// </remarks>
    [SugarTable("PLAT_MATERIAL_INDUSTRY", IsCreateTableFiledSort = true)]
    public class PlatMaterialIndustry : BaseModel
    {
        /// <summary>
        /// 行业编码（如 electronics / pharma）
        /// </summary>
        [SugarColumn(ColumnDescription = "行业编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 行业名称
        /// </summary>
        [SugarColumn(ColumnDescription = "行业名称", IsNullable = false, Length = 50)]
        public string? Name { get; set; } = string.Empty;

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
    }
}
