using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 角色-用户表
    /// </summary>
    [SqlSugar.SugarTable("SYS_ROLE_USER", IsCreateTableFiledSort = true)]
    public class SysRoleUser : BaseModel
    {
        /// <summary>
        /// 角色ID
        /// </summary>
        [SugarColumn(ColumnDescription = "角色ID", IsNullable = false)]
        public decimal RoleId { get; set; }

        /// <summary>
        /// 用户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "用户ID", IsNullable = false)]
        public decimal UserId { get; set; }

    }
}
