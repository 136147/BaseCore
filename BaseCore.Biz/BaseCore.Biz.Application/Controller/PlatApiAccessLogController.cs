namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台令牌日志（外部系统用 API Token 调平台接口的访问记录）
    /// </summary>
    /// <remarks>
    /// 日志由全局 <c>ApiAccessLogFilter</c> 自动写入（请求带 API Token 才会落一条），界面只读、可清理。
    /// 平台管理员看到的是全部调用；租户身份进「日志管理 → 令牌日志」时按自己租户过滤。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台令牌日志", Description = "接口访问日志（API Token）")]
    public class PlatApiAccessLogController(IApiAccessLogService ApiAccessLogService) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<ApiAccessLogOutDto>> List(ApiAccessLogSearchDto data)
        {
            return await ApiAccessLogService.GetPageListAsync(data);
        }

        /// <summary>
        /// 按主键查询
        /// </summary>
        [HttpPost]
        public async Task<ApiAccessLogOutDto?> Get(IdRequest request)
        {
            return await ApiAccessLogService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 批量删除（清理历史日志）
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ApiAccessLogService.DelByIdsAsync(request.Ids);
        }
    }
}
