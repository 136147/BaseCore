using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台用户-角色关联表
    /// </summary>
    [SugarTable("PLAT_ROLE_USER", IsCreateTableFiledSort = true)]
    public class PlatRoleUser : BaseModel
    {
        /// <summary>
        /// 用户ID（关联SysUser.Id）
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID", IsNullable = false)]
        public decimal UserId { get; set; }

        /// <summary>
        /// 角色ID（关联PlatRole.Id）
        /// </summary>
        [SugarColumn(ColumnDescription = "角色ID", IsNullable = false)]
        public decimal RoleId { get; set; }
    }
}
