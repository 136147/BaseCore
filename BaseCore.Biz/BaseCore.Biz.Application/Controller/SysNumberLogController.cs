using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 流水号生成日志
    /// </summary>
    /// <remarks>
    /// 日志由流水号生成服务（<c>SysNumberRuleService.GenerateAsync</c>）在生成事务里写入
    /// （规则Code / 起始号码 / 结束号码 / 生成数量 / 操作人 / 生成时间），界面只读 + 可清理历史：
    /// 不允许新增或修改，避免“改日志掩盖取号事实”。
    /// 只返回当前登录租户的日志（<see cref="BaseCore.DBCore.Domain.BaseServiceT{TDb, TSaveDto, TOutDto, TSearchDto}"/> 默认按租户隔离）。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "流水号日志", Description = "流水号生成日志")]
    public class SysNumberLogController(ISysNumberLogService SysNumberLogService) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询（当前租户，按规则编码/时间等条件筛选）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysNumberLogOutDto>> List(SysNumberLogSearchDto data)
        {
            return await SysNumberLogService.GetPageListAsync(data);
        }

        /// <summary>
        /// 按主键查询
        /// </summary>
        [HttpPost]
        public async Task<SysNumberLogOutDto?> Get(IdRequest request)
        {
            return await SysNumberLogService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 批量删除（清理历史日志）
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysNumberLogService.DelByIdsAsync(request.Ids);
        }
    }
}
