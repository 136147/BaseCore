using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 租户操作日志
    /// </summary>
    /// <remarks>
    /// 只提供查询与清理：记录由全局操作日志过滤器写入，界面不改写历史。
    /// 只返回当前租户（租户管理端）产生的日志。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "操作日志", Description = "租户管理端操作日志")]
    public class SysOperationLogController(ISysOperationLogService SysOperationLogService) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询（仅租户操作，按登录租户隔离）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysOperationLogOutDto>> List(SysOperationLogSearchDto data)
        {
            data.QueryParams.FiledParams.Add(new FiledParam
            {
                FiledName = "isPlatform",
                FiledValue = "false",
                ConditionalType = ConditionalType.Equal
            });

            return await SysOperationLogService.GetPageListAsync(data);
        }

        /// <summary>
        /// 按主键查询
        /// </summary>
        [HttpPost]
        public async Task<SysOperationLogOutDto?> Get(IdRequest request)
        {
            return await SysOperationLogService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 批量删除（清理历史日志）
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysOperationLogService.DelByIdsAsync(request.Ids);
        }
    }
}
