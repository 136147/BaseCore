using BaseCore.DBCore.Model.Base;

using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 菜单表
    /// </summary>
    [SugarTable("SYS_MENU", IsCreateTableFiledSort = true)]
    public class SysMenu : BaseMst
    {
        /// <summary>
        /// 父菜单ID
        /// </summary>
        [SugarColumn(ColumnDescription = "父菜单ID")]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 菜单编号-自动生成，唯一，不能修改
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单编号", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 菜单名称
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 权限编号
        /// </summary>
        [SugarColumn(ColumnDescription = "权限编号", IsNullable = true, Length = 200)]
        public string? PermissionCode { get; set; }

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单描述", IsNullable = false, Length = 100)]
        public string? Description { get; set; } = string.Empty;

        /// <summary>
        /// 路由路径，如 /user/list
        /// </summary>
        [SugarColumn(ColumnDescription = "相对地址", IsNullable = true, Length = 200)]
        public string? Path { get; set; }

        /// <summary>
        /// 图标
        /// </summary>
        [SugarColumn(ColumnDescription = "图标", IsNullable = true, Length = 200)]
        public string? Icon { get; set; }

        /// <summary>
        /// 类型
        /// </summary>
        [SugarColumn(ColumnDescription= "类型", IsNullable = false)]
        public SysMenuEnum Type { get; set; } = SysMenuEnum.Menu;

        /// <summary>
        /// 是否自定义，默认 false，true 则表示该菜单项为用户自定义添加的，不受系统预设菜单的增删改影响，通常用于用户个性化定制菜单或高度定制的页面
        /// </summary>
        [SugarColumn(ColumnDescription = "是否自定义", IsNullable = false)]
        public bool IsCustom { get; set; } = false;

        /// <summary>
        /// 是否显示
        /// </summary>
        [SugarColumn(ColumnDescription = "是否显示", IsNullable = false)]
        public bool IsVisible { get; set; }

        /// <summary>
        /// 是否记录操作日志（只对「按钮」类型有意义，默认 true）
        /// </summary>
        /// <remarks>
        /// 按钮的 PermissionCode 就是它调用的接口权限码：把它关掉，该接口的写操作不再进「操作日志」。
        /// 默认 true —— 新增的按钮自动记录，只有管理员显式关掉的才不记。
        /// </remarks>
        [SugarColumn(ColumnDescription = "记录操作日志", IsNullable = false)]
        public bool IsLogOperation { get; set; } = true;

        /// <summary>
        /// 切换页签 / 刷新页面时是否重建查询条件（默认 false = 保留上次的查询条件）
        /// </summary>
        [SugarColumn(ColumnDescription = "切换时刷新界面", IsNullable = false)]
        public bool IsRefreshOnSwitch { get; set; }

        /// <summary>
        /// 排序
        /// </summary>
        [SugarColumn(ColumnDescription = "排序", IsNullable = false)]
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 所属应用编码（SYS_APP.Code）；为空表示当前前端界面（内置 local 应用）
        /// </summary>
        /// <remarks>
        /// 只有「页签」类型真正参与页面打开：打开地址 = 应用地址 + Path（+ ?Token=xxx）；
        /// 外部前端页面会被后台用 iframe 承载，Token 以查询参数传给外部服务。
        /// </remarks>
        [SugarColumn(ColumnDescription = "所属应用", IsNullable = true, Length = 20)]
        public string? AppCode { get; set; }

        /// <summary>
        /// 打开方式：页签内打开（默认）/ 新窗口打开
        /// </summary>
        /// <remarks>
        /// 新窗口不占后台页签：前端导航直接渲染成 <c>target="_blank"</c> 链接，
        /// 目标是外部应用时同样开新窗口（承载页里仍是 iframe，Token 拼接逻辑只有一份）。
        /// </remarks>
        [SugarColumn(ColumnDescription = "打开方式", IsNullable = false)]
        public SysMenuOpenModeEnum OpenMode { get; set; } = SysMenuOpenModeEnum.Tab;

    }
}
