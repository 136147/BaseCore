using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 租户信息表
    /// </summary>
    [SugarTable("SYS_TENANT", IsCreateTableFiledSort = true)]
    public class SysTenant : BaseCode
    {
        /// <summary>
        /// 行政区划代码
        /// </summary>
        [SugarColumn(Length = 6, IsNullable = false, ColumnDescription = "行政区划代码")]
        public string? RegionCode { get; set; }

        /// <summary>
        /// 地址
        /// </summary>
        [SugarColumn(Length = 200, IsNullable = true, ColumnDescription = "地址")]
        public string? AddRess { get; set; }

        /// <summary>
        /// 如果是共享数据库+TenantId隔离，不需要存储数据库连接串
        /// </summary>
        [SugarColumn(Length = 200, IsNullable = true, ColumnDescription = "数据库连接串")]
        public string? DbConnectionString { get; set; }

        /// <summary>
        /// 数据库类型
        /// </summary>
        [SugarColumn(IsNullable = true, DefaultValue = "SqlServer", ColumnDescription = "数据库类型")]
        public string? DbType { get; set; } = "PostgreSQL";

        /// <summary>
        /// 域名绑定
        /// </summary>
        [SugarColumn(IsNullable = true, ColumnDescription = "域名绑定")]
        public string? Host { get; set; }

        /// <summary>
        /// 状态
        /// </summary>
        [SugarColumn(IsNullable = false, DefaultValue = "1", ColumnDescription = "状态: 0-待审核 1-启用 2-试用中 3-已过期 4-已禁用")]
        public SysTenantEnum Status { get; set; } = SysTenantEnum.启用;

        /// <summary>
        /// 状态变更原因
        /// </summary>
        [SugarColumn(Length = 200, IsNullable = true, ColumnDescription = "状态变更原因")]
        public string? StatusReason { get; set; }

        /// <summary>
        /// 套餐过期时间
        /// </summary>
        [SugarColumn(IsNullable = true,  ColumnDescription = "套餐过期时间")]
        public DateTime? ExpireTime { get; set; }

        /// <summary>
        /// 试用开始时间
        /// </summary>
        [SugarColumn(IsNullable = true,  ColumnDescription = "试用开始时间")]
        public DateTime? TrialStartTime { get; set; }

        /// <summary>
        /// 试用结束时间
        /// </summary>
        [SugarColumn(IsNullable = true, ColumnDescription = "试用结束时间")]
        public DateTime? TrialEndTime { get; set; }

        /// <summary>
        /// 联系人
        /// </summary>
        [SugarColumn(Length = 50, IsNullable = true, ColumnDescription = "联系人")]
        public string? ContactPerson { get; set; }

        /// <summary>
        /// 联系电话
        /// </summary>
        [SugarColumn(Length = 20, IsNullable = true, ColumnDescription = "联系电话")]
        public string? ContactPhone { get; set; }

        /// <summary>
        /// 联系邮箱
        /// </summary>
        [SugarColumn(Length = 100, IsNullable = true, ColumnDescription = "联系邮箱")]
        public string? ContactEmail { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(Length = 500, IsNullable = true, ColumnDescription = "备注")]
        public string? Remark { get; set; }
    }
}
