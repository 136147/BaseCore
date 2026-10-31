using System.ComponentModel;

namespace BaseCore
{
    /// <summary>
    /// 用户类型枚举
    /// </summary>
    public enum SysUserTypeEnum
    {
        /// <summary>
        /// 租户用户（默认）
        /// </summary>
        [Description("租户用户")]
        TenantUser = 0,

        /// <summary>
        /// 平台管理员
        /// </summary>
        [Description("平台管理员")]
        PlatformAdmin = 1,

        /// <summary>
        /// 超级管理员（内置，同时拥有平台和租户权限）
        /// </summary>
        [Description("超级管理员")]
        SuperAdmin = 2
    }
}
