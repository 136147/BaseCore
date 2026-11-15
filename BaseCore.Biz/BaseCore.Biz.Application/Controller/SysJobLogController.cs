using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 定时任务执行明细（只读）
    /// </summary>
    /// <remarks>
    /// 明细由调度服务通过 <c>/api/UiJobReport/Report</c> 写入，界面只读；不再提供增删改，
    /// 避免人工「造」执行记录。查看时按任务 Id 过滤（<see cref="SysJobLogSearchDto.JobId"/>）。
    /// 保留期与操作日志分开：明细量大，后续要单独清理时只改这里。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "定时任务日志", Description = "定时任务执行明细（只读）")]
    public class SysJobLogController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 分页数据（按任务过滤，可查看全部）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysJobLogOutDto>> List(SysJobLogSearchDto data)
        {
            data ??= new SysJobLogSearchDto();

            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = data.PageSize <= 0 ? 15 : data.PageSize;

            RefAsync<int> total = 0;
            var query = Db.Queryable<SysJobLog>()
                .NotDel()
                .WhereIF(data.JobId > 0, x => x.JobId == data.JobId)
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
                    // 排查时看的是这两个：实际打出去的完整地址（含主机与查询串）与请求参数原文。
                    // 少了它们，界面上的「请求地址 / 传入参数」两列永远是空的。
                    FullUrl = x.FullUrl,
                    RequestParams = x.RequestParams,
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
