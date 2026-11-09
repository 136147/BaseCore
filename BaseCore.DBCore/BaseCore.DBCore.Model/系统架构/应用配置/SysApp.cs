using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 应用配置表（前端服务）
    /// </summary>
    /// <remarks>
    /// 一个「应用」= 一个前端服务的访问入口：
    /// <list type="bullet">
    /// <item>内部前端：与后台同源的路由前缀（如内置的 local = 当前后台界面，地址留空即可）；</item>
    /// <item>外部前端：另一个独立部署的前端服务，配置绝对地址（如 http://10.0.0.8:8080）。</item>
    /// </list>
    /// 菜单（SYS_MENU / PLAT_MENU）的 AppCode 指向本表 Code，页签打开时按应用拼出最终地址并把 Token 拼上去。
    /// </remarks>
    [SugarTable("SYS_APP", IsCreateTableFiledSort = true)]
    public class SysApp : BaseCode
    {
        /// <summary>
        /// 应用类型
        /// </summary>
        [SugarColumn(ColumnDescription = "应用类型", IsNullable = false)]
        public SysAppTypeEnum AppType { get; set; } = SysAppTypeEnum.Internal;

        /// <summary>
        /// 应用地址：内部前端可为相对前缀（如 /admin，留空=当前站点），外部前端必须是 http(s) 绝对地址。
        /// 打开菜单时 = 本地址 + 菜单 Path（+ ?Token=xxx）
        /// </summary>
        [SugarColumn(ColumnDescription = "应用地址", IsNullable = true, Length = 500)]
        public string? Url { get; set; }

        /// <summary>
        /// 是否默认应用（所属应用为空时用它，且不允许删除）
        /// </summary>
        [SugarColumn(ColumnDescription = "是否默认应用", IsNullable = false)]
        public bool IsDefault { get; set; }

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "描述", IsNullable = true, Length = 200)]
        public string? Description { get; set; }
    }
}

namespace BaseCore
{
    /// <summary>
    /// 应用类型：1=内部前端（同源，相对地址）、2=外部前端（独立域名，绝对地址）
    /// </summary>
    /// <remarks>
    /// 成员名必须是英文标识符：数据字典 <c>APP_TYPE</c> 的编码直接取成员名，
    /// 界面文案取 <see cref="DescriptionAttribute"/>（中文）。
    /// </remarks>
    public enum SysAppTypeEnum
    {
        /// <summary>
        /// 内部前端：与后台同一个站点（同源）的前端服务，地址是相对前缀
        /// </summary>
        [Description("内部前端")]
        Internal = 1,

        /// <summary>
        /// 外部前端：独立部署、独立域名的前端服务，地址是绝对地址
        /// </summary>
        [Description("外部前端")]
        External = 2
    }
}
