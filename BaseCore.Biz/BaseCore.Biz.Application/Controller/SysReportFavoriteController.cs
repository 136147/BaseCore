namespace BaseCore.Biz.Application.Controller;

/// <summary>
/// 报表收藏：当前用户的收藏列表与收藏/取消收藏切换。
/// </summary>
/// <remarks>
/// 收藏是个人动作，不单独建菜单按钮：两个动作都登记到 <c>sys_report:list</c>
/// （能看报表列表的人才能收藏），见 DomainStartup 的 PermissionMapRegistry 登记。
/// </remarks>
[ApiDescriptionSettings("报表服务", Tag = "报表收藏服务", Description = "个人收藏的报表")]
public class SysReportFavoriteController(ISysReportFavoriteService Service) : IDynamicApiController
{
    /// <summary>
    /// 当前用户的收藏列表
    /// </summary>
    [HttpPost]
    public async Task<List<SysReportFavoriteOutDto>> List()
    {
        return await Service.ListAsync();
    }

    /// <summary>
    /// 切换收藏状态
    /// </summary>
    [HttpPost]
    public async Task<ReportFavoriteResult> Toggle(IdRequest request)
    {
        var (favorited, message) = await Service.ToggleAsync(request.Id);
        return new ReportFavoriteResult
        {
            Favorited = favorited,
            Message = message
        };
    }
}
