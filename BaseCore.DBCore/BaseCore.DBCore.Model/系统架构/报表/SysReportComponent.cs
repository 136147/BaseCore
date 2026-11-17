using SqlSugar;

namespace BaseCore.DBCore.Model;

/// <summary>
/// 报表组件（看板/画布设计器的可复用组件模板）
/// </summary>
/// <remarks>
/// 为什么要单独建表：画布组件的「外观」是 Props JSON（文本内容、图表类型、字号颜色、绑定字段…），
/// 用户把调好的组件存成模板后，设计器左侧组件库可以直接拖进来，不用每次重复调属性。
/// 这里只存模板，不存「组件在画布上的位置」——位置属于具体报表的 CanvasDef。
/// </remarks>
[SugarTable("SYS_REPORT_COMPONENT", IsCreateTableFiledSort = true)]
[SugarIndex("index_{table}_Type",
    nameof(TenantId), OrderByType.Desc,
    nameof(ComponentType), OrderByType.Desc)]
public class SysReportComponent : BaseCode
{
    /// <summary>
    /// 组件类型：0 文本 / 1 表格 / 2 图表 / 3 参数 / 4 图片 / 5 分隔线
    /// （与 <c>ReportCanvasModel</c> 的 Type 字符串一一对应，见 ReportHost designer.js 的 TYPE_SIZES）
    /// </summary>
    [SugarColumn(ColumnDescription = "组件类型")]
    public int ComponentType { get; set; }

    /// <summary>
    /// 组件属性 JSON（ReportCanvasSpec.Components[].Props；保存时原样写回画布）
    /// </summary>
    [SugarColumn(ColumnDescription = "组件属性JSON", ColumnDataType = "text", IsNullable = true)]
    public string? Props { get; set; }

    /// <summary>
    /// 默认宽度（像素，空 = 按类型默认尺寸）
    /// </summary>
    [SugarColumn(ColumnDescription = "默认宽度", IsNullable = true)]
    public int? Width { get; set; }

    /// <summary>
    /// 默认高度（像素，空 = 按类型默认尺寸）
    /// </summary>
    [SugarColumn(ColumnDescription = "默认高度", IsNullable = true)]
    public int? Height { get; set; }

    /// <summary>
    /// 排序号（组件库列表按它升序）
    /// </summary>
    [SugarColumn(ColumnDescription = "排序号")]
    public int SortNo { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    [SugarColumn(ColumnDescription = "备注", Length = 200, IsNullable = true)]
    public string? Remark { get; set; }
}
