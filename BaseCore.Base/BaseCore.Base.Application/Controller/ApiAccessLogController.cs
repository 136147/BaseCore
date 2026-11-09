namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 接口访问日志
    /// </summary>
    /// <remarks>
    /// 只提供查询与清理：日志由框架/接入方写入，界面不改写历史。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "接口访问日志", Description = "接口访问日志")]
    public class ApiAccessLogController(IApiAccessLogService ApiAccessLogService) : IDynamicApiController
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
        /// 批量删除
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ApiAccessLogService.DelByIdsAsync(request.Ids);
        }
    }
}
