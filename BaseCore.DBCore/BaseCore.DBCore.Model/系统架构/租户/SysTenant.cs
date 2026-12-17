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
        public string? RegionCode { get; set; } = string.Empty;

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
        /// 所属物料行业（存 PLAT_MATERIAL_INDUSTRY.Code，空 = 未指定）
        /// </summary>
        /// <remarks>
        /// <para>租户使用公共物料信息（物料主数据、物料分类、物料属性）时按这个行业做默认过滤：
        /// 一个租户一个主行业（如中医药 TCM、电子装配 EL），不是多选；确实跨行业经营的租户先留空，
        /// 后续要放开时再改成关联表，不在这一列上塞逗号分隔的多值。</para>
        /// <para>存的是行业编码（大写），不是行业主键：物料的 <c>IndustryCode</c> 也是编码，
        /// 过滤时两边能直接比较；服务层保存前会校验编码在「公共数据 · 物料行业」里存在且启用。</para>
        /// <para>这是“默认过滤条件”而不是硬约束：租户仍可看到其它行业的公共数据（平台维护的公共主表），
        /// 只是物料选择弹窗默认落在本行业上、允许手动切换。</para>
        /// </remarks>
        [SugarColumn(Length = 50, IsNullable = true, ColumnDescription = "所属物料行业编码")]
        public string? MaterialIndustryCode { get; set; }

        /// <summary>
        /// 状态
        /// </summary>
        /// <remarks>
        /// 默认值是「待审核」：新增租户只是提交了开通申请，必须由平台管理员在「租户审核」页审核通过后才变成「启用」。
        /// 早先这里的默认值是「启用」，而新增表单又不带状态字段，于是新租户不经过审核就直接启用、直接能登录。
        /// </remarks>
        [SugarColumn(IsNullable = false, DefaultValue = "0", ColumnDescription = "状态: 0-待审核 1-启用 2-试用中 3-已过期 4-已禁用")]
        public SysTenantEnum Status { get; set; } = SysTenantEnum.WaitAudit;

        /// <summary>
        /// 是否系统内置租户（基础数据模板租户）
        /// </summary>
        /// <remarks>
        /// 为 true 的行是平台维护“标准基础数据”的模板租户（编码 BASEDATA）：
        /// 不出现在登录页租户下拉里、不允许删除、不允许做状态流转，只用于新租户审核通过后拷贝基础数据。
        /// </remarks>
        [SugarColumn(IsNullable = false, DefaultValue = "false", ColumnDescription = "是否系统内置租户")]
        public bool IsSystem { get; set; }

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
        /// 试用开始时间（已弃用）
        /// </summary>
        /// <remarks>到期时间统一由 <see cref="ExpireTime"/> 一条线表达（试用中也是一个到期时间），
        /// 新数据不再写入该列；保留列只为兼容历史数据，界面与接口都不再使用。</remarks>
        [SugarColumn(IsNullable = true,  ColumnDescription = "试用开始时间")]
        public DateTime? TrialStartTime { get; set; }

        /// <summary>
        /// 试用结束时间（已弃用）
        /// </summary>
        /// <remarks>同 <see cref="TrialStartTime"/>：不再写入、不再展示，试用期到期看 <see cref="ExpireTime"/>。</remarks>
        [SugarColumn(IsNullable = true, ColumnDescription = "试用结束时间")]
        public DateTime? TrialEndTime { get; set; }

        /// <summary>
        /// 是否永久有效（无限有效期）
        /// </summary>
        /// <remarks>
        /// <para>为 true 时不再要求填 <see cref="ExpireTime"/>、也不会被自动补成“一年后”，
        /// 界面把到期时间显示成「永久有效」。</para>
        /// <para>到期只有这一条线：<see cref="ExpireTime"/>（试用中的租户同样写这里，只是默认 30 天），
        /// 「永久有效」时该列清空。历史列 <see cref="TrialStartTime"/>/<see cref="TrialEndTime"/> 已弃用。</para>
        /// </remarks>
        [SugarColumn(IsNullable = false, DefaultValue = "false", ColumnDescription = "是否永久有效")]
        public bool IsPermanent { get; set; }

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
