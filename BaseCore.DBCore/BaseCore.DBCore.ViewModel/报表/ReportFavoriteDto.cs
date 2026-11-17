namespace BaseCore.DBCore.ViewModel;

/// <summary>
/// 报表现有收藏项（含报表信息，前端一次拉完就知道哪些行是已收藏）
/// </summary>
public class SysReportFavoriteOutDto : SysReportFavorite
{
    /// <summary>
    /// 报表编码（发布页/运行页用）
    /// </summary>
    public string? ReportCode { get; set; }

    /// <summary>
    /// 报表名称
    /// </summary>
    public string? ReportName { get; set; }

    /// <summary>
    /// 报表类别
    /// </summary>
    public string? Category { get; set; }

    /// <summary>
    /// 布局方式（0 表格 / 1 图表 / 2 自由画布 / 3 单元格）
    /// </summary>
    public int LayoutMode { get; set; }
}

/// <summary>
/// 切换收藏的结果
/// </summary>
public class ReportFavoriteResult
{
    /// <summary>
    /// 切换后是否处于「已收藏」状态
    /// </summary>
    public bool Favorited { get; set; }

    /// <summary>
    /// 提示文案
    /// </summary>
    public string? Message { get; set; }
}
