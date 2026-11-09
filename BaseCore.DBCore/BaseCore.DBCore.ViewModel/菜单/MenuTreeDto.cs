using System.Collections.Generic;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 导航树节点（系统菜单 SysMenu 与平台菜单 PlatMenu 共用同一形状）
    /// </summary>
    /// <remarks>
    /// 只包含“能点进去的节点”（Type = 菜单 / 页签），按钮类型不参与导航；
    /// 不继承实体，避免把 IsCustom/Description 等导航用不到的列带给前端。
    /// </remarks>
    public class MenuTreeOut
    {
        /// <summary>
        /// 菜单主键
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 父级菜单主键（0 表示顶级）
        /// </summary>
        public decimal MstId { get; set; }

        /// <summary>
        /// 菜单编码（如 sys_user）
        /// </summary>
        public string? Code { get; set; }

        /// <summary>
        /// 菜单名称
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 路由路径（如 /sys/user）
        /// </summary>
        public string? Path { get; set; }

        /// <summary>
        /// 图标（FontAwesome 6，如 fa-solid fa-users）
        /// </summary>
        public string? Icon { get; set; }

        /// <summary>
        /// 节点类型：0=菜单 1=页签 2=按钮（导航树里只会出现 0/1）
        /// </summary>
        public int Type { get; set; }

        /// <summary>
        /// 权限码（如 sys_user:list），目录节点通常为空
        /// </summary>
        public string? PermissionCode { get; set; }

        /// <summary>
        /// 排序号
        /// </summary>
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 是否可见
        /// </summary>
        public bool IsVisible { get; set; }

        /// <summary>
        /// 切换页签 / 刷新页面时是否重建查询条件（false = 保留上次的查询条件）
        /// </summary>
        public bool IsRefreshOnSwitch { get; set; }

        /// <summary>
        /// 所属应用编码（空 = 当前前端界面）
        /// </summary>
        public string? AppCode { get; set; }

        /// <summary>
        /// 所属应用类型：1=内部前端 2=外部前端（AppCode 为空或应用被禁用时为空）
        /// </summary>
        public int? AppType { get; set; }

        /// <summary>
        /// 所属应用地址：内部前端是相对前缀（可空），外部前端是绝对地址
        /// </summary>
        public string? AppUrl { get; set; }

        /// <summary>
        /// 打开方式：0=页签打开 1=新窗口打开（新窗口不占页签）
        /// </summary>
        public int OpenMode { get; set; }

        /// <summary>
        /// 子节点
        /// </summary>
        public List<MenuTreeOut> Children { get; set; } = new List<MenuTreeOut>();
    }
}
