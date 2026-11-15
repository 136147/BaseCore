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
            var pageSize = data.PageSize <= 0 ? 15 : data.PageSize;

            // 平台身份不需要租户过滤，但查询还是显式摘掉全局租户过滤器，避免受当前登录身份影响
            RefAsync<int> total = 0;
            var query = DbScope.ForPlatform(Db.Queryable<SysJob>())
                .NotDel()
                .WhereIF(!string.IsNullOrWhiteSpace(data.Code), x => x.Code!.Contains(data.Code!))
                .WhereIF(!string.IsNullOrWhiteSpace(data.Name), x => x.Name!.Contains(data.Name!));

            // 表头查询行与排序统一走标准管线：页面上「授权方式 / 最近结果 / 启用状态」三列改成字典后，
            // 下拉提交的就是这些真实列，不接 Where(data) 的话平台侧的筛选与点表头排序全是死的。
            // 用户没点排序时默认按租户分组（跨租户总览按租户聚在一起才看得懂），
            // 标准管线在没给排序字段时会补一个「主键倒序」当决胜列。
            if (string.IsNullOrWhiteSpace(data.QueryParams?.SortField))
            {
                data.QueryParams ??= new QueryParams();
                data.QueryParams.SortField = nameof(SysJob.TenantId);
                data.QueryParams.SortDesc = false;
            }

            var rows = await query
                .Where(data)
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
                    RuntimeStatus = x.RuntimeStatus,
                    LastRunTime = x.LastRunTime,
                    NextRunTime = x.NextRunTime,
                    LastStatus = x.LastStatus,
                    LastMessage = x.LastMessage,
                    RunCount = x.RunCount,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            // 跨租户总览必须能看出「这条任务是谁家的」：列表有「归属」列、查询行有同名下拉，
            // 显示名统一由 TenantScopeLabels 解析（平台项显示「平台」，查不到回落编码）。
            var tenantNames = await TenantScopeLabels.NamesAsync(Db, rows.Select(x => x.TenantId));
            foreach (var row in rows)
            {
                row.TenantName = tenantNames.Label(row.TenantId);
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

        /// <summary>
        /// 「归属」列的下拉候选（平台项 + 所有租户）
        /// </summary>
        /// <remarks>
        /// 页面的查询行要把 tenantId 做成下拉，候选只能来自服务端（前端没有租户清单）。
        /// 与消息中心三页同一个数据源：<see cref="TenantScopeLabels.OptionsAsync"/>，不要再各查一次 SYS_TENANT。
        /// </remarks>
        [HttpPost]
        public Task<List<TenantOptionDto>> Tenants() => TenantScopeLabels.OptionsAsync(Db);
    }
}
