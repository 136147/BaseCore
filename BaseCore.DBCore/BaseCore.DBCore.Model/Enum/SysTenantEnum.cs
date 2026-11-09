using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 租户状态
    /// 状态：0-待审核 1-启用 2-试用中 3-已过期 4-已禁用 5-已注销 6-已驳回
    /// </summary>
    /// <remarks>
    /// 成员名必须是英文标识符：数据字典 <c>TENANT_STATUS</c> 的编码直接取成员名（English），
    /// 界面文案取 <see cref="DescriptionAttribute"/>（中文）。改文案只改 Description，不要改成中文成员名。
    /// </remarks>
    public enum SysTenantEnum
    {
        /// <summary>
        /// 待审核 - 注册后等待管理员审核
        /// </summary>
        [Description("待审核")]
        WaitAudit = 0,

        /// <summary>
        /// 启用 - 正常使用状态
        /// </summary>
        [Description("启用")]
        Enabled = 1,

        /// <summary>
        /// 试用中 - 试用期内，功能可能受限
        /// </summary>
        [Description("试用中")]
        Trial = 2,

        /// <summary>
        /// 已过期 - 套餐到期未续费
        /// </summary>
        [Description("已过期")]
        Expired = 3,

        /// <summary>
        /// 已禁用 - 管理员手动禁用（欠费、违规等）
        /// </summary>
        [Description("已禁用")]
        Disabled = 4,

        /// <summary>
        /// 已注销 - 租户主动注销或被删除
        /// </summary>
        [Description("已注销")]
        Cancelled = 5,

        /// <summary>
        /// 已驳回 - 平台审核不通过（与「已禁用」区分：禁用是已开通租户被停用，驳回是申请没通过）
        /// </summary>
        [Description("已驳回")]
        Rejected = 6
    }
}
