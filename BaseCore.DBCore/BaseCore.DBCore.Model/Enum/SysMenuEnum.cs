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
    public enum SysMenuEnum
    {
        /// <summary>
        /// 菜单
        /// </summary>
        [Description("菜单")]
        菜单 = 0,

        /// <summary>
        /// 页签
        /// </summary>
        [Description("页签")]
        页签 = 1,

        /// <summary>
        /// 按钮
        /// </summary>
        [Description("按钮")]
        按钮 = 2

    }

    /// <summary>
    /// 数据权限类型
    /// </summary>
    public enum DataScopeType
    {
        [Description("全部")]
        全部 = 1,
        [Description("组织")]
        组织 = 2,
        [Description("自己")]
        自己 = 4,
    }

}
