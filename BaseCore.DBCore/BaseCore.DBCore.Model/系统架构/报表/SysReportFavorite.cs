using SqlSugar;

namespace BaseCore.DBCore.Model;

/// <summary>
/// 报表收藏：一个人对一张报表最多一条（软删后原行可复活）。
/// </summary>
/// <remarks>
/// 为什么单独建表而不是并到 SYS_REPORT：收藏是「人 × 报表」的多对多关系，
/// 换人换租户互不影响；放到报表行里只能记一个最后收藏人，退出登录就丢。
/// </remarks>
[SugarTable("SYS_REPORT_FAVORITE", IsCreateTableFiledSort = true)]
[SugarIndex("index_{table}_User_Report",
    nameof(TenantId), OrderByType.Asc,
    nameof(UserId), OrderByType.Asc,
    nameof(ReportId), OrderByType.Asc,
    true)]
public class SysReportFavorite : BaseEntity
{
    /// <summary>
    /// 报表主键
    /// </summary>
    [SugarColumn(ColumnDescription = "报表主键")]
    public decimal ReportId { get; set; }

    /// <summary>
    /// 收藏人用户主键
    /// </summary>
    [SugarColumn(ColumnDescription = "用户主键")]
    public decimal UserId { get; set; }

    /// <summary>
    /// 排序号（收藏列表按它升序，其次按创建时间倒序）
    /// </summary>
    [SugarColumn(ColumnDescription = "排序号")]
    public int SortNo { get; set; }
}
