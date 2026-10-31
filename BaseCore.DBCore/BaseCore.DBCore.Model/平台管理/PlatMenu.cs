using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台管理菜单表
    /// </summary>
    [SugarTable("PLAT_MENU", IsCreateTableFiledSort = true)]
    public class PlatMenu : BaseMst
    {
        /// <summary>
        /// 父菜单ID
        /// </summary>
        [SugarColumn(ColumnDescription = "父菜单ID")]
        public override decimal MstId { get; set; }

        /// <summary>
        /// 菜单编码
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单编码", IsNullable = false, Length = 30)]
        public string? Code { get; set; }

        /// <summary>
        /// 菜单名称
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; }

        /// <summary>
        /// 权限标识（如 "plat:tenant:list"）
        /// </summary>
        [SugarColumn(ColumnDescription = "权限标识", IsNullable = true, Length = 200)]
        public string? PermissionCode { get; set; }

        /// <summary>
        /// 描述
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单描述", IsNullable = true, Length = 100)]
        public string? Description { get; set; }

        /// <summary>
        /// 路由路径
        /// </summary>
        [SugarColumn(ColumnDescription = "路由路径", IsNullable = true, Length = 200)]
        public string? Path { get; set; }

        /// <summary>
        /// 图标（FontAwesome 6）
        /// </summary>
        [SugarColumn(ColumnDescription = "图标", IsNullable = true, Length = 200)]
        public string? Icon { get; set; }

        /// <summary>
        /// 类型：菜单/页签/按钮
        /// </summary>
        [SugarColumn(ColumnDescription = "类型", IsNullable = false)]
        public SysMenuEnum Type { get; set; } = SysMenuEnum.菜单;

        /// <summary>
        /// 是否显示
        /// </summary>
        [SugarColumn(ColumnDescription = "是否显示", IsNullable = false)]
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// 排序号
        /// </summary>
        [SugarColumn(ColumnDescription = "排序号", IsNullable = false)]
        public decimal OrderNo { get; set; }
    }
}
