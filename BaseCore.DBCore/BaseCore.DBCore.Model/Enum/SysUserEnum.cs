using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 用户状态枚举
    /// </summary>
    public enum SysUserEnum
    {
        /// <summary>
        /// 未审核
        /// </summary>
        WaitAudit,

        /// <summary>
        /// 正常
        /// </summary>
        Normal,

        /// <summary>
        /// 禁用
        /// </summary>
        Disabled,

        /// <summary>
        /// 锁定
        /// </summary>
        Locked
    }
}
