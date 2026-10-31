using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 角色信息表
    /// </summary>
    [SugarTable("SYS_ROLE", IsCreateTableFiledSort = true)]
    public class SysRole : BaseModel
    {
        /// <summary>
        /// 角色名称
        /// </summary>
        [SugarColumn(ColumnDescription = "角色名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; }

        /// <summary>
        /// 是否系统内置角色，内置角色不允许删除和修改权限，只能修改名称，系统内置角色可以在代码中预定义一些常用的角色，例如管理员、普通用户等，方便后续权限控制和分配
        /// </summary>
        [SugarColumn(ColumnDescription = "是否系统内置角色", IsNullable = false)]
        public bool IsSys { get; set; } = false;

        /// <summary>
        /// 是否超级管理角色
        /// </summary>
        [SugarColumn(ColumnDescription = "是否超级管理角色", IsNullable = false)]
        public bool IsSuperAdmin { get; set; } = false;

        /// <summary>
        /// 角色类型：0=租户角色, 1=平台角色
        /// </summary>
        [SugarColumn(ColumnDescription = "角色类型", IsNullable = false, DefaultValue = "0")]
        public SysRoleTypeEnum RoleType { get; set; } = SysRoleTypeEnum.TenantRole;

    }
}
