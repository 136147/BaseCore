using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台「运维管理 → 任务执行日志」：跨租户只读视图
    /// </summary>
    /// <remarks>
    /// 与租户侧 <c>SysJobLogController</c> 的区别只有一处：这里摘掉租户过滤器，能看到全部租户的执行明细，
    /// 用于判断「某个任务是不是整体在失败」。明细本身由调度服务写入，平台侧不提供增删改。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台任务日志", Description = "跨租户查看定时任务执行明细（只读）")]
    public class PlatJobLogController(ISqlSugarClient Db) : IDynamicApiController
    {
        [HttpPost]
        public async Task<PagedRes<SysJobLogOutDto>> List(SysJobLogSearchDto data)
        {
            data ??= new SysJobLogSearchDto();

            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = data.PageSize <= 0 ? 10 : data.PageSize;

            RefAsync<int> total = 0;
            var query = DbScope.ForPlatform(Db.Queryable<SysJobLog>())
                .NotDel()
                .WhereIF(data.JobId > 0, x => x.JobId == data.JobId)
                .WhereIF(!string.IsNullOrWhiteSpace(data.JobCode), x => x.JobCode!.Contains(data.JobCode!))
                .WhereIF(!string.IsNullOrWhiteSpace(data.TenantId), x => x.TenantId == data.TenantId)
                .OrderBy(x => x.StartTime, OrderByType.Desc);

            var rows = await query
                .Select(x => new SysJobLogOutDto
                {
                    Id = x.Id,
                    JobId = x.JobId,
                    JobCode = x.JobCode,
                    JobName = x.JobName,
                    Core = x.Core,
                    Url = x.Url,
                    HttpMethod = x.HttpMethod,
                    TriggerType = x.TriggerType,
                    StartTime = x.StartTime,
                    EndTime = x.EndTime,
                    DurationMs = x.DurationMs,
                    StatusCode = x.StatusCode,
                    IsSuccess = x.IsSuccess,
                    Message = x.Message,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            return new PagedRes<SysJobLogOutDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }
    }
}
