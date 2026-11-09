using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using BaseCore.Biz.Domain;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台「运维管理 → 定时任务」：跨租户只读视图
    /// </summary>
    /// <remarks>
    /// 任务的增删改在各租户后台自己的「运维管理 → 定时任务」里维护（租户管理员最了解自家接口），
    /// 平台侧只负责总览：看哪些租户配了任务、跑成什么样。所以这里只给 List，不提供写接口，
    /// 也就没有跨租户改配置的越权面。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台定时任务", Description = "跨租户查看定时任务（只读）")]
    public class PlatJobController(ISqlSugarClient Db) : IDynamicApiController
    {
        [HttpPost]
        public async Task<PagedRes<SysJobOutDto>> List(SysJobSearchDto data)
        {
            data ??= new SysJobSearchDto();

            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = data.PageSize <= 0 ? 10 : data.PageSize;

            // 平台身份不需要租户过滤，但查询还是显式摘掉全局租户过滤器，避免受当前登录身份影响
            RefAsync<int> total = 0;
            var query = DbScope.ForPlatform(Db.Queryable<SysJob>())
                .NotDel()
                .WhereIF(!string.IsNullOrWhiteSpace(data.Code), x => x.Code!.Contains(data.Code!))
                .WhereIF(!string.IsNullOrWhiteSpace(data.Name), x => x.Name!.Contains(data.Name!))
                .OrderBy(x => x.TenantId)
                .OrderBy(x => x.Code);

            var rows = await query
                .Select(x => new SysJobOutDto
                {
                    Id = x.Id,
                    Code = x.Code,
                    Name = x.Name,
                    Core = x.Core,
                    JobGroup = x.JobGroup,
                    Cron = x.Cron,
                    Url = x.Url,
                    HttpMethod = x.HttpMethod,
                    AuthType = x.AuthType,
                    AuthHeaderName = x.AuthHeaderName,
                    TimeoutSeconds = x.TimeoutSeconds,
                    RetryCount = x.RetryCount,
                    Remark = x.Remark,
                    IsEnabled = x.IsEnabled,
                    LastRunTime = x.LastRunTime,
                    NextRunTime = x.NextRunTime,
                    LastStatus = x.LastStatus,
                    LastMessage = x.LastMessage,
                    RunCount = x.RunCount,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            foreach (var row in rows)
            {
                row.LastStatusText = SysJobService.DescribeStatus(row.LastStatus);
                row.AuthTypeText = SysJobAuthType.Describe(row.AuthType);
            }

            return new PagedRes<SysJobOutDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }
    }
}
