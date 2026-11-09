using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore
{
    /// <summary>
    /// 菜单类型
    /// </summary>
    /// <remarks>
    /// 成员名必须是英文标识符：数据字典 <c>MENU_TYPE</c> 的编码直接取成员名，
    /// 界面文案取 <see cref="DescriptionAttribute"/>（中文）。
    /// </remarks>
    public enum SysMenuEnum
    {
        /// <summary>
        /// 菜单（一级导航，挂子节点）
        /// </summary>
        [Description("菜单")]
        Menu = 0,

        /// <summary>
        /// 页签（可打开的页面）
        /// </summary>
        [Description("页签")]
        Tab = 1,

        /// <summary>
        /// 按钮（权限点）
        /// </summary>
        [Description("按钮")]
        Button = 2

    }

    /// <summary>
    /// 数据权限类型
    /// </summary>
    /// <remarks>
    /// 数据字典 <c>DATA_SCOPE</c> 直接由这个枚举生成（编码 = 枚举名英文、值 = 数字、名称 = Description），
    /// 所以界面下拉的文案、库里 <c>SYS_ROLE.DATASCOPE</c> / <c>SYS_USER.DATASCOPE</c> 的数字要改就在这里改，
    /// 不要再往 DBSeedService 里另写一份文案。
    /// 0 = 跟随角色：只用于用户级覆盖（用户不设范围），角色级只用 1/2/4。
    /// </remarks>
    public enum DataScopeType
    {
        /// <summary>
        /// 跟随角色（仅用户级：用户不单独设范围）
        /// </summary>
        [Description("跟随角色")]
        FollowRole = 0,

        /// <summary>
        /// 全部数据（不套数据范围过滤）
        /// </summary>
        [Description("全部数据")]
        All = 1,

        /// <summary>
        /// 本组织及下级
        /// </summary>
        [Description("本组织及下级")]
        Org = 2,

        /// <summary>
        /// 仅本人（按 CreatedId 过滤）
        /// </summary>
        [Description("仅本人")]
        Self = 4,
    }

}
