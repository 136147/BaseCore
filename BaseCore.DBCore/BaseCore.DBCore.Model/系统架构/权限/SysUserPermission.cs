using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户菜单授权表
    /// </summary>
    [SugarTable("SYS_USER_PERMISSION", IsCreateTableFiledSort = true)]
    public class SysUserPermission : BaseMst
    {
        /// <summary>
        /// 用户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID")]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 菜单ID
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单ID")]
        public decimal MenuId { get; set; }

        /// <summary>
        /// 菜单数据
        /// </summary>
        [Navigate(NavigateType.OneToOne, nameof(MenuId))]
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        [JsonIgnore]
        public SysMenu? SysMenu { get; set; }

        /// <summary>
        /// 授权码
        /// </summary>
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        public string? PermissionCode { get => this.SysMenu?.PermissionCode; }//?防止空引用

    }
}
