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
        [SugarColumn(ColumnDescription = "菜单编号", IsNullable = false, Length = 20)]
        public string? Code { get; set; }

        /// <summary>
        /// 菜单名称
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; }

        /// <summary>
        /// 权限编号
        /// </summary>
        [SugarColumn(ColumnDescription = "权限编号", IsNullable = true, Length = 200)]
        public string? PermissionCode { get; set; }

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单描述", IsNullable = false, Length = 100)]
        public string? Description { get; set; }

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
        public SysMenuEnum Type { get; set; } = SysMenuEnum.菜单;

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
        /// 排序
        /// </summary>
        [SugarColumn(ColumnDescription = "排序", IsNullable = false)]
        public decimal OrderNo { get; set; }

    }
}
