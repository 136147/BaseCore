using System.Threading.Tasks;
using Furion.DynamicApiController;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Biz.Application
{
    /// <summary>
    /// 打印日志查询 / 上报
    /// </summary>
    /// <remarks>
    /// <c>List</c> 给后台「运维管理 → 打印日志」与打印服务页面共用；
    /// <c>Write</c> 给打印服务（浏览器里点了「打印」「预览」）回填——这两步只发生在客户端，
    /// 服务端接口调不到，所以必须留一个上报口。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "打印日志", Description = "打印任务与打印动作日志")]
    public class PrintLogController(ISysPrintLogService ISysPrintLogService) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询
        /// </summary>
        [HttpPost]
        public Task<PagedRes<SysPrintLogOutDto>> List(SysPrintLogSearchDto search)
        {
            return ISysPrintLogService.GetPageListAsync(search ?? new SysPrintLogSearchDto());
        }

        /// <summary>
        /// 上报一条打印动作日志（打印服务页面调用）
        /// </summary>
        [HttpPost]
        public Task<bool> Write(PrintLogWriteRequest request)
        {
            // 没带来源时按「界面」记：这一层只服务打印服务页面（外部系统直接用 PrintJob/Invoke，
            // 入队那一跳已经在 SysPrintTaskService 里记成 api 来源了）。
            return ISysPrintLogService.WriteAsync(request, string.IsNullOrWhiteSpace(request?.Source) ? "web" : request.Source);
        }
    }
}
