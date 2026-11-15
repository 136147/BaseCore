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
        SuperAdmin = 2,

        /// <summary>
        /// 服务账号：给接口令牌 / 定时任务这类「机器身份」用的账号，<b>不允许登录</b>。
        /// </summary>
        /// <remarks>
        /// 用途是把「谁签发了令牌」与「令牌代表谁写数据」分开：业务表的创建人/修改人落在服务账号上，
        /// 审计时一眼能看出是哪个系统写的，而不是某位员工的账号。
        /// 登录入口（租户登录 / 平台登录）会直接拒绝这个类型。
        /// </remarks>
        [Description("服务账号")]
        Service = 3
    }
}
