using System.ComponentModel;

namespace BaseCore
{
    /// <summary>
    /// 角色类型枚举
    /// </summary>
    public enum SysRoleTypeEnum
    {
        /// <summary>
        /// 租户角色
        /// </summary>
        [Description("租户角色")]
        TenantRole = 0,

        /// <summary>
        /// 平台角色
        /// </summary>
        [Description("平台角色")]
        PlatformRole = 1
    }
}
