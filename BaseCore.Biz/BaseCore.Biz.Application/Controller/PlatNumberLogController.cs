using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台流水号生成日志
    /// </summary>
    /// <remarks>
    /// <para>
    /// 平台管理端「日志管理 → 流水号日志」页专用：只返回平台自己（<c>TenantId = PLATFORM</c>）生成的号码记录，
    /// 数据由 <c>SysNumberRuleService.GenerateAsync</c> 在生成事务里写入，页面只读 + 可清理历史。
    /// </para>
    /// <para>
    /// 与 <c>PlatNumberRuleController</c> 同理：平台令牌的 <c>DataTenantId</c> 是 PLATFORM，
    /// <c>BaseServiceT</c> 的租户收口已经限定在平台自己的行上，这里不再写租户条件。
    /// 平台管理员看到的不是「所有租户的号码」，跨租户核对请用租户自己的「流水号日志」页。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台流水号日志", Description = "平台管理端流水号生成日志")]
    public class PlatNumberLogController(ISysNumberLogService SysNumberLogService) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询（平台自己的日志，按规则编码/时间等条件筛选）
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
