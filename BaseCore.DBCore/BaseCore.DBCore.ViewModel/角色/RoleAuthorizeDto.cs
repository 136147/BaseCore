using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 角色授权弹窗里的菜单节点
    /// </summary>
    /// <remarks>
    /// 与导航树 <see cref="MenuTreeOut"/> 的区别：<b>包含按钮节点</b>。
    /// 接口级权限码（如 <c>sys_user:list</c>）挂在“按钮”类型的菜单上，
    /// 授权时必须能勾选按钮，否则只能控制菜单可见性、控制不了动作权限。
    /// 另外这里不带 Path/Icon，弹窗只需要 Id/名称/类型/权限码。
    /// </remarks>
    public class RoleAuthorizeMenuOut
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
        /// 权限码（如 sys_user:list），目录/分组节点通常为空
        /// </summary>
        public string? PermissionCode { get; set; }

        /// <summary>
        /// 节点类型：0=菜单 1=页签 2=按钮
        /// </summary>
        public int Type { get; set; }

        /// <summary>
        /// 是否可见
        /// </summary>
        public bool IsVisible { get; set; }

        /// <summary>
        /// 排序号
        /// </summary>
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 子节点
        /// </summary>
        public List<RoleAuthorizeMenuOut> Children { get; set; } = new List<RoleAuthorizeMenuOut>();
    }

    /// <summary>
    /// 角色授权数据：全量菜单树（租户菜单或平台菜单）+ 该角色已勾选的菜单主键
    /// </summary>
    public class RoleAuthorizeOut
    {
        /// <summary>
        /// 角色主键
        /// </summary>
        public decimal RoleId { get; set; }

        /// <summary>
        /// 角色名称
        /// </summary>
        public string? RoleName { get; set; }

        /// <summary>
        /// 角色描述/编码（平台角色显示编码，租户角色为空）
        /// </summary>
        public string? RoleDescription { get; set; }

        /// <summary>
        /// 是否内置角色（内置角色/超级管理员角色的权限由代码控制，界面只读）
        /// </summary>
        public bool IsBuiltIn { get; set; }

        /// <summary>
        /// 该角色已授权的菜单主键（弹窗初始勾选状态）
        /// </summary>
        public List<decimal> MenuIds { get; set; } = new List<decimal>();

        /// <summary>
        /// 全量菜单树
        /// </summary>
        public List<RoleAuthorizeMenuOut> Menus { get; set; } = new List<RoleAuthorizeMenuOut>();
    }

    /// <summary>
    /// 角色授权保存入参：整棵树“勾选结果全量覆盖”
    /// </summary>
    /// <remarks>
    /// 语义是<b>全量覆盖</b>：传进来的 <see cref="MenuIds"/> 就是保存后该角色拥有的全部菜单，
    /// 没在列表里的既有授权会被移除（服务层按差集做增/删，不会先删后加）。
    /// </remarks>
    public class RoleAuthorizeSaveDto
    {
        /// <summary>
        /// 角色主键
        /// </summary>
        public decimal RoleId { get; set; }

        /// <summary>
        /// 勾选的菜单主键（可包含父级目录节点，用于回显）
        /// </summary>
        public List<decimal> MenuIds { get; set; } = new List<decimal>();
    }
}
