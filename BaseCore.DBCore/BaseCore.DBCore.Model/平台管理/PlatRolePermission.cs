using SqlSugar;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台角色-菜单权限关联表
    /// </summary>
    [SugarTable("PLAT_ROLE_PERMISSION", IsCreateTableFiledSort = true)]
    public class PlatRolePermission : BaseMst
    {
        /// <summary>
        /// 角色ID（关联PlatRole.Id）
        /// </summary>
        [SugarColumn(ColumnDescription = "角色ID")]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 菜单ID（关联PlatMenu.Id）
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单ID")]
        public decimal MenuId { get; set; }

        /// <summary>
        /// 菜单导航属性
        /// </summary>
        [Navigate(NavigateType.OneToOne, nameof(MenuId))]
        [SugarColumn(IsIgnore = true)]
        [JsonIgnore]
        public PlatMenu? PlatMenu { get; set; }

        /// <summary>
        /// 权限标识（从菜单导航读取）
        /// </summary>
        [SugarColumn(IsIgnore = true)]
        public string? PermissionCode { get => this.PlatMenu?.PermissionCode; }
    }
}
