using BaseCore.Core.Logging.SystemLog;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 定时任务调度对接（供 BaseCore.JobHost 使用）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 调度宿主是独立进程，不直接连库：它拿「定时任务令牌」（Scopes 含 <c>job:*</c>）调这两个接口：
    /// <see cref="Jobs"/> 拉本租户要跑的配置，<see cref="Report"/> 回传执行结果。
    /// 这样调度侧只需要 <c>JobHost:ApiBaseUrl</c> + 令牌，部署位置自由（同机/异机/容器皆可）。
    /// </para>
    /// <para>
    /// 身份与租户来自令牌 claim（JwtHandler 写入 <c>TenantId</c> / <c>IsPlatformUser</c>）：
    /// 租户令牌只看到本租户的任务；平台令牌（PLATFORM）能看到全部租户的任务，
    /// 但回传的明细行按任务自身的 TenantId 落库，不会串租户。
    /// </para>
    /// <para>
    /// 动作名取 Jobs/Report，不在「控制器:动词」约定表里，也不会被权限码拦——令牌调用本身就会 Succeed 所有 requirement。
    /// </para>
    /// <para>
    /// <b>明细行走队列</b>：<see cref="Report"/> 只更新 <c>SYS_JOB</c> 的汇总字段（界面要立刻看到「上次运行」），
    /// 明细行交给 <see cref="IJobLogWriter"/>：消息模块启用时进 <c>basecore.job.log</c> 队列异步落库，
    /// 关闭时直写。高频任务（每分钟一次）不会把回传接口拖成写库瓶颈。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "定时任务调度对接", Description = "调度服务拉取任务配置与回传执行结果")]
    public class UiJobReportController(ISqlSugarClient Db, IJobLogWriter JobLogWriter) : IDynamicApiController
    {
        /// <summary>单次最多返回的任务数（防御性上限，正常租户远小于此）</summary>
        public const int MaxJobsPerPull = 1000;

        /// <summary>
        /// 拉取要调度的任务（只返回启用的）
        /// </summary>
        /// <remarks>
        /// 返回全量启用任务：调度侧按「任务签名」比对，签名没变就不重建触发器，所以这个接口可以高频轮询。
        /// </remarks>
        [HttpPost]
        public async Task<List<SysJobOutDto>> Jobs()
        {
            var rows = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.IsEnabled)
                .OrderBy(x => x.Code)
                .Take(MaxJobsPerPull)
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
                    Params = x.Params,
                    Headers = x.Headers,
                    TimeoutSeconds = x.TimeoutSeconds,
                    RetryCount = x.RetryCount,
                    Remark = x.Remark,
                    TenantId = x.TenantId,
                    IsEnabled = x.IsEnabled,
                    LastRunTime = x.LastRunTime,
                    NextRunTime = x.NextRunTime,
                    LastStatus = x.LastStatus,
                    LastMessage = x.LastMessage,
                    RunCount = x.RunCount
                })
                .ToListAsync();

            return rows;
        }

        /// <summary>
        /// 回传一次执行结果：写明细 + 更新任务汇总
        /// </summary>
        [HttpPost]
        public async Task<bool> Report(SysJobRunReport data)
        {
            if (data is null || data.JobId <= 0)
            {
                throw Oops.Oh("回传数据缺少任务 Id！");
            }

            var now = DateTime.Now;
            var job = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.Id == data.JobId)
                .FirstAsync();

            var startTime = data.StartTime ?? now;
            var endTime = data.EndTime ?? now;
            var success = data.IsSuccess;
            var status = success ? SysJobStatus.Success : SysJobStatus.Failed;

            var log = new SysJobLog
            {
                Id = YitIdHelper.NextId(),
                JobId = data.JobId,
                JobCode = job?.Code ?? data.JobCode,
                JobName = job?.Name ?? data.JobName,
                Core = job?.Core ?? data.Core,
                Url = job?.Url ?? data.Url,
                // 完整地址与传入参数只认调度侧回传值：任务配置里的 Url 是相对路径，拼出来的绝对地址取决于
                // 「服务地址 / JobHost:ApiBaseUrl」，回填配置值看不出去到底打到了哪里，排查时没有意义。
                FullUrl = Truncate(data.FullUrl, 500),
                RequestParams = data.RequestParams,
                HttpMethod = job?.HttpMethod ?? data.HttpMethod,
                TriggerType = string.IsNullOrWhiteSpace(data.TriggerType) ? "Cron" : data.TriggerType,
                StartTime = startTime,
                EndTime = endTime,
                DurationMs = data.DurationMs,
                StatusCode = data.StatusCode,
                IsSuccess = success,
                Message = Truncate(data.Message, 1000),
                // 任务可能已被删除：那时用回传里带的编码辨认，租户沿用令牌身份
                TenantId = job?.TenantId ?? HttpContextHelper.TenantId,
                CreatedId = HttpContextHelper.UserId,
                IsDeleted = false,
                IsEnabled = true,
                CreatedTime = now
            };

            await JobLogWriter.WriteAsync(log);

            if (job is not null)
            {
                var message = Truncate(
                    success
                        ? $"HTTP {data.StatusCode}，耗时 {data.DurationMs} ms"
                        : $"HTTP {data.StatusCode}，耗时 {data.DurationMs} ms，{data.Message}",
                    500);

                await Db.Updateable<SysJob>()
                    .SetColumns(x => x.LastRunTime == startTime)
                    .SetColumns(x => x.LastStatus == status)
                    .SetColumns(x => x.LastMessage == message)
                    .SetColumns(x => x.RunCount == x.RunCount + 1)
                    .SetColumns(x => x.UpdatedTime == now)
                    .Where(x => x.Id == data.JobId)
                    .ExecuteCommandAsync();

                if (data.NextRunTime.HasValue)
                {
                    await Db.Updateable<SysJob>()
                        .SetColumns(x => x.NextRunTime == data.NextRunTime.Value)
                        .Where(x => x.Id == data.JobId)
                        .ExecuteCommandAsync();
                }
            }

            return true;
        }

        /// <summary>
        /// 截断到指定长度（列宽有限，超长会直接报 22001）
        /// </summary>
        private static string? Truncate(string? text, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            return text.Length <= maxLength ? text : text[..maxLength];
        }
    }
}
