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
        [SugarColumn(ColumnDescription = "菜单编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 菜单名称
        /// </summary>
        [SugarColumn(ColumnDescription = "菜单名称", IsNullable = false, Length = 20)]
        public string? Name { get; set; } = string.Empty;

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
        public SysMenuEnum Type { get; set; } = SysMenuEnum.Menu;

        /// <summary>
        /// 是否显示
        /// </summary>
        [SugarColumn(ColumnDescription = "是否显示", IsNullable = false)]
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// 是否记录操作日志（只对「按钮」类型有意义，默认 true）
        /// </summary>
        [SugarColumn(ColumnDescription = "记录操作日志", IsNullable = false)]
        public bool IsLogOperation { get; set; } = true;

        /// <summary>
        /// 切换页签 / 刷新页面时是否重建查询条件（默认 false = 保留上次的查询条件）
        /// </summary>
        [SugarColumn(ColumnDescription = "切换时刷新界面", IsNullable = false)]
        public bool IsRefreshOnSwitch { get; set; }

        /// <summary>
        /// 排序号
        /// </summary>
        [SugarColumn(ColumnDescription = "排序号", IsNullable = false)]
        public decimal OrderNo { get; set; }

        /// <summary>
        /// 所属应用编码（SYS_APP.Code）；为空表示当前前端界面（内置 local 应用）
        /// </summary>
        [SugarColumn(ColumnDescription = "所属应用", IsNullable = true, Length = 20)]
        public string? AppCode { get; set; }

        /// <summary>
        /// 打开方式：页签内打开（默认）/ 新窗口打开
        /// </summary>
        [SugarColumn(ColumnDescription = "打开方式", IsNullable = false)]
        public SysMenuOpenModeEnum OpenMode { get; set; } = SysMenuOpenModeEnum.Tab;
    }
}
