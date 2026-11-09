using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台角色表
    /// </summary>
    [SugarTable("PLAT_ROLE", IsCreateTableFiledSort = true)]
    public class PlatRole : BaseModel
    {
        /// <summary>
        /// 角色名称
        /// </summary>
        [SugarColumn(ColumnDescription = "角色名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 角色编码（SuperAdmin, Auditor, Operator）
        /// </summary>
        [SugarColumn(ColumnDescription = "角色编码", IsNullable = false, Length = 30)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 是否系统内置角色，内置角色不允许删除
        /// </summary>
        [SugarColumn(ColumnDescription = "是否系统内置", IsNullable = false)]
        public bool IsSys { get; set; } = false;

        /// <summary>
        /// 是否超级管理角色
        /// </summary>
        [SugarColumn(ColumnDescription = "是否超级管理员角色", IsNullable = false)]
        public bool IsSuperAdmin { get; set; } = false;

        /// <summary>
        /// 角色描述
        /// </summary>
        [SugarColumn(ColumnDescription = "角色描述", IsNullable = true, Length = 200)]
        public string? Description { get; set; }
    }
}
