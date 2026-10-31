using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 租户-用户授权信息表
    /// </summary>
    [SugarTable("SYS_TENANT_USER", IsCreateTableFiledSort = true)]
    public class SysTenantUser : BaseModel
    {

        /// <summary>
        /// 用户Id
        /// </summary>
        [SugarColumn(IsNullable = false, ColumnDescription = "用户Id")]
        public decimal UserId { get; set; }

        /// <summary>
        /// 租户表的ID
        /// </summary>
        [SugarColumn(IsNullable = false, ColumnDescription = "租户ID")]
        public decimal TenantDbId { get; set; }

    }
}
