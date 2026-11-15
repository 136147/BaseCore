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
            var pageSize = data.PageSize <= 0 ? 15 : data.PageSize;

            RefAsync<int> total = 0;
            var query = DbScope.ForPlatform(Db.Queryable<SysJobLog>())
                .NotDel()
                .WhereIF(data.JobId > 0, x => x.JobId == data.JobId)
                .WhereIF(!string.IsNullOrWhiteSpace(data.JobCode), x => x.JobCode!.Contains(data.JobCode!))
                .WhereIF(!string.IsNullOrWhiteSpace(data.TenantId), x => x.TenantId == data.TenantId);

            // 没点表头排序时默认「最近执行在最上面」；点了排序就交给 Where(data) 里的排序字段（它是主序）。
            if (string.IsNullOrWhiteSpace(data.QueryParams?.SortField))
            {
                query = query.OrderBy(x => x.StartTime, OrderByType.Desc);
            }

            // 表头查询行（「归属」下拉、成功/失败、HTTP 状态、时间区间）和排序都由这一层收口；
            // 漏了它，页面上选了条件也不会生效（PlatJob/List 就是这么补上的）。
            var rows = await query
                .Where(data)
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

            // 「归属」列：跨租户查看执行明细时，光有编码分不清是谁的任务，
            // 所以列表统一回填 TenantName（查询行同名下拉走 Tenants 接口）。
            var tenantNames = await TenantScopeLabels.NamesAsync(Db, rows.Select(x => x.TenantId));
            foreach (var row in rows)
            {
                row.TenantName = tenantNames.Label(row.TenantId);
            }

            return new PagedRes<SysJobLogOutDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }

        /// <summary>
        /// 「归属」列的下拉候选（平台项 + 所有租户）
        /// </summary>
        [HttpPost]
        public Task<List<TenantOptionDto>> Tenants() => TenantScopeLabels.OptionsAsync(Db);
    }
}
