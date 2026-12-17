using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 报表定义：引用一个数据集，再描述怎么展示（表格 / 画布看板 / 类 Excel）
    /// </summary>
    /// <remarks>
    /// <para>版式相关的内容存 JSON，随迭代扩展不用改表：</para>
    /// <list type="bullet">
    /// <item><see cref="ColumnDef"/>：表格列定义（字段/标题/宽度/格式/汇总/对齐）；</item>
    /// <item><see cref="ChartDef"/>：<b>历史字段</b>（「图表」类型已取消，没有任何界面再写它，只为老数据留库）；</item>
    /// <item><see cref="CanvasDef"/>：自由布局画布 / 类 Excel 的 JSON（<c>{canvas:{...}, components:[...]}</c>），
    /// 同一份 JSON 既用于屏幕渲染也用于服务端 HTML→PDF；</item>
    /// <item><see cref="ParamDef"/>：报表层对数据集参数的覆盖（默认值、隐藏、联动等）。</item>
    /// </list>
    /// <para>发布后写 <c>SYS_MENU</c> / <c>PLAT_MENU</c> 一行页签（路径 <c>/report/view/{Code}</c>），
    /// 并把菜单 Id 记在 <see cref="MenuId"/>；撤销发布时软删该行并清空 <see cref="MenuId"/>。</para>
    /// </remarks>
    [SugarTable("SYS_REPORT", IsCreateTableFiledSort = true)]
    public class SysReport : BaseCode
    {
        /// <summary>
        /// 分类（可空，用于报表目录分组，如「销售」「财务」）
        /// </summary>
        [SugarColumn(ColumnDescription = "分类", IsNullable = true, Length = 50)]
        public string? Category { get; set; }

        /// <summary>
        /// 数据集 Id（<c>SYS_REPORT_DATASET</c>）
        /// </summary>
        [SugarColumn(ColumnDescription = "数据集Id", IsNullable = false, DefaultValue = "0")]
        public decimal DatasetId { get; set; }

        /// <summary>
        /// 布局模式（0 表格 / 1 画布看板），见 <see cref="ReportLayoutModeEnum"/>
        /// </summary>
        [SugarColumn(ColumnDescription = "布局模式", IsNullable = false, DefaultValue = "0")]
        public int LayoutMode { get; set; }

        /// <summary>
        /// 表格列定义（JSON）
        /// </summary>
        [SugarColumn(ColumnDescription = "列定义", ColumnDataType = "text", IsNullable = true)]
        public string? ColumnDef { get; set; }

        /// <summary>
        /// 图表定义（JSON）
        /// </summary>
        [SugarColumn(ColumnDescription = "图表定义", ColumnDataType = "text", IsNullable = true)]
        public string? ChartDef { get; set; }

        /// <summary>
        /// 画布定义（JSON）：<c>{canvas:{width,height,unit,grid}, components:[{id,type,x,y,w,h,props,z}]}</c>
        /// </summary>
        [SugarColumn(ColumnDescription = "画布定义", ColumnDataType = "text", IsNullable = true)]
        public string? CanvasDef { get; set; }

        /// <summary>
        /// 背景定义（JSON）：<c>{mode:"default|image|none", url:"…", fileId:0, fit:"cover|contain|repeat"}</c>。
        /// <para>
        /// 单独一列而不是塞进 CanvasDef，是因为<strong>表格报表没有画布</strong>：报表整页铺、看板铺在画布上，
        /// 两者各存一份同一形状的 JSON，设计器、运行页、大屏、组件工作室都只按它渲染。
        /// </para>
        /// <para>
        /// mode 为空/缺失按 default（内置「浅色渐变 + 细网格」）；fileId 是上传的 SYS_FILE 主键，
        /// 换图/重置时前端带上它，服务端把旧图一并删掉（避免存储里堆垃圾）。
        /// </para>
        /// </summary>
        [SugarColumn(ColumnDescription = "背景定义", ColumnDataType = "text", IsNullable = true)]
        public string? BackgroundDef { get; set; }

        /// <summary>
        /// 报表参数覆盖（JSON）
        /// </summary>
        [SugarColumn(ColumnDescription = "参数覆盖", ColumnDataType = "text", IsNullable = true)]
        public string? ParamDef { get; set; }

        /// <summary>
        /// 行级权限规则（JSON 数组，见 <c>ReportScope.RowRule</c>）：
        /// <c>[{field,op,source,value}]</c>，例如只看自己 <c>{field:"ownerId",source:"userId"}</c>
        /// </summary>
        [SugarColumn(ColumnDescription = "行级权限规则", ColumnDataType = "text", IsNullable = true)]
        public string? RowScopeDef { get; set; }

        /// <summary>
        /// 列级权限规则（JSON 数组，见 <c>ReportScope.ColumnRule</c>）：
        /// <c>[{field,permissionCode}]</c>，没有该权限码的用户看不到这一列
        /// </summary>
        [SugarColumn(ColumnDescription = "列级权限规则", ColumnDataType = "text", IsNullable = true)]
        public string? ColumnScopeDef { get; set; }

        /// <summary>
        /// 每页行数（默认 50，表格分页；画布按画布自身分页）
        /// </summary>
        [SugarColumn(ColumnDescription = "每页行数", IsNullable = false, DefaultValue = "50")]
        public int PageSize { get; set; } = 50;

        /// <summary>
        /// 纸张（A4 / A3 / Letter 等，打印与 PDF 用）
        /// </summary>
        [SugarColumn(ColumnDescription = "纸张", IsNullable = true, Length = 20)]
        public string? PaperSize { get; set; } = "A4";

        /// <summary>
        /// 纸张方向（Portrait 纵向 / Landscape 横向）
        /// </summary>
        [SugarColumn(ColumnDescription = "纸张方向", IsNullable = true, Length = 20)]
        public string? Orientation { get; set; } = "Portrait";

        /// <summary>
        /// 打印模板 Id（可空，指向 <c>SYS_PRINT_TEMPLATE</c>，需要套打/自定义打印时使用）
        /// </summary>
        [SugarColumn(ColumnDescription = "打印模板Id", IsNullable = true)]
        public decimal? PrintTemplateId { get; set; }

        /// <summary>
        /// 是否跨租户报表（只有平台身份 + <c>plat_report:cross_tenant</c> 权限可运行）
        /// </summary>
        [SugarColumn(ColumnDescription = "跨租户报表", IsNullable = false)]
        public bool CrossTenant { get; set; }

        /// <summary>
        /// 发布后落库的菜单 Id（<c>SYS_MENU</c> / <c>PLAT_MENU</c>）；为空表示未发布
        /// </summary>
        [SugarColumn(ColumnDescription = "发布菜单Id", IsNullable = true)]
        public decimal? MenuId { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 500)]
        public string? Remark { get; set; }
    }
}
