namespace BaseCore.Biz.Application.Controller
{
    using System.IO;

    /// <summary>
    /// 报表订阅服务：CRUD + 立即执行 + 执行日志 + 下载最近快照
    /// </summary>
    [ApiDescriptionSettings("报表服务", Tag = "报表订阅服务", Description = "报表定时快照与执行日志")]
    public class SysReportSubscriptionController(ISysReportSubscriptionService Service)
        : IBaseTController<SysReportSubscriptionSaveDto, SysReportSubscriptionOutDto, SysReportSubscriptionSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await Service.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysReportSubscriptionOutDto> Get(IdRequest request)
        {
            return await Service.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysReportSubscriptionOutDto>> List(SysReportSubscriptionSearchDto data)
        {
            return await Service.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysReportSubscriptionSaveDto data)
        {
            return await Service.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysReportSubscriptionSaveDto data)
        {
            return await Service.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysReportSubscriptionSaveDto> data)
        {
            return await Service.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 立即执行一次（生成快照并写执行日志）
        /// </summary>
        [HttpPost]
        public async Task<ReportSubscriptionRunResult> Run(IdRequest request)
        {
            return await Service.RunNowAsync(request.Id);
        }

        /// <summary>
        /// 执行日志分页
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysReportSubscriptionLogOutDto>> Logs(SysReportSubscriptionLogSearchDto data)
        {
            return await Service.GetLogsAsync(data);
        }

        /// <summary>
        /// 下载最近一次成功生成的快照
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Download(IdRequest request)
        {
            var (bytes, fileName, error) = await Service.DownloadLatestAsync(request.Id);
            if (bytes is null)
            {
                return new BadRequestObjectResult(new { message = error ?? "没有可下载的快照。" });
            }

            return new FileStreamResult(new MemoryStream(bytes), "text/csv; charset=utf-8")
            {
                FileDownloadName = string.IsNullOrWhiteSpace(fileName) ? "report.csv" : fileName
            };
        }
    }
}
