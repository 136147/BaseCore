using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 租户状态
    /// 状态：0-待审核 1-启用 2-试用中 3-已过期 4-已禁用 5-已注销
    /// </summary>
    public enum SysTenantEnum
    {
        /// <summary>
        /// 待审核 - 注册后等待管理员审核
        /// </summary>
        [Description("待审核")]
        待审核 = 0,

        /// <summary>
        /// 启用 - 正常使用状态
        /// </summary>
        [Description("启用")]
        启用 = 1,

        /// <summary>
        /// 试用中 - 试用期内，功能可能受限
        /// </summary>
        [Description("试用中")]
        试用中 = 2,

        /// <summary>
        /// 已过期 - 套餐到期未续费
        /// </summary>
        [Description("已过期")]
        已过期 = 3,

        /// <summary>
        /// 已禁用 - 管理员手动禁用（欠费、违规等）
        /// </summary>
        [Description("已禁用")]
        已禁用 = 4,

        /// <summary>
        /// 已注销 - 租户主动注销或被删除
        /// </summary>
        [Description("已注销")]
        已注销 = 5
    }
}
