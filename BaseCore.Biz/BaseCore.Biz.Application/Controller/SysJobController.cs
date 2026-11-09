using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 定时任务服务（配置面）
    /// </summary>
    /// <remarks>
    /// 只维护「什么时候、以什么方式、调哪个接口」的配置；真正的触发在独立宿主 <c>BaseCore.JobHost</c> 里，
    /// 它读同一张 SYS_JOB、按 Cron 建触发器，执行完调 <c>POST /api/UiJobReport/Report</c> 回写结果。
    /// 权限码：<c>sys_job:list|add|upd|del</c> 走通用约定，<c>SetStatus</c>（启停）在 JwtHandler 里显式登记。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "定时任务服务", Description = "定时任务（接口级调度配置）")]
    public class SysJobController(ISysJobService ISysJobService)
        : IBaseTController<SysJobSaveDto, SysJobOutDto, SysJobSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ISysJobService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysJobOutDto> Get(IdRequest request)
        {
            return await ISysJobService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysJobOutDto>> List(SysJobSearchDto data)
        {
            return await ISysJobService.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysJobSaveDto data)
        {
            return await ISysJobService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysJobSaveDto data)
        {
            return await ISysJobService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysJobSaveDto> data)
        {
            return await ISysJobService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 启用 / 停用（停用的任务调度侧会移除触发器）
        /// </summary>
        [HttpPost]
        public async Task<bool> SetStatus(SysJobSetStatusRequest data)
        {
            return await ISysJobService.SetStatusAsync(data.Id, data.Enabled);
        }

        /// <summary>
        /// 立即执行一次（写手动触发时间，调度服务几秒内认领执行；执行中会反映到「运行状态」列）
        /// </summary>
        [HttpPost]
        public async Task<bool> Trigger(SysJobTriggerRequest data)
        {
            return await ISysJobService.TriggerAsync(data.Id);
        }
    }
}
