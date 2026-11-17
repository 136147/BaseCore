namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 报表分享链接（管理端）：报表管理 / 报表工作台都调这一组接口
    /// </summary>
    /// <remarks>
    /// <para>一个报表一条<b>固定</b>链接：<c>Ensure</c> 第一次生成令牌，之后再调只回同一个地址；
    /// 要让老链接失效用 <c>Reset</c>，要临时关掉用 <c>SetEnabled</c>。</para>
    /// <para>权限码：分享属于改报表配置，统一挂 <c>sys_report:upd</c>（在 DomainStartup 里登记），
    /// 不单开按钮——否则每个能看报表的角色都要重新勾一次分享权限。</para>
    /// </remarks>
    [ApiDescriptionSettings("报表服务", Tag = "报表分享", Description = "报表/看板的固定分享链接")]
    public class SysReportShareController(ISysReportShareService SysReportShareService) : IDynamicApiController
    {
        /// <summary>
        /// 取固定分享地址（没有就创建）
        /// </summary>
        /// <remarks><c>ExpiresDays</c> 只在新建时生效（默认 30 天、0 = 永不过期）；已有链接改有效期走 <c>SetExpiry</c>。</remarks>
        [HttpPost]
        public async Task<SysReportShareOutDto> Ensure(ReportShareRequest request)
        {
            return await SysReportShareService.EnsureAsync(request.ReportId, request.ExpiresDays);
        }

        /// <summary>
        /// 改有效期（令牌不变；<c>ExpiresDays=0</c> = 永不过期）
        /// </summary>
        [HttpPost]
        public async Task<SysReportShareOutDto> SetExpiry(ReportShareRequest request)
        {
            return await SysReportShareService.SetExpiryAsync(request.ReportId, request.ExpiresDays);
        }

        /// <summary>
        /// 停用 / 启用分享链接
        /// </summary>
        [HttpPost]
        public async Task<SysReportShareOutDto> SetEnabled(ReportShareRequest request)
        {
            return await SysReportShareService.SetEnabledAsync(request.ReportId, request.Enabled);
        }

        /// <summary>
        /// 重置令牌（老链接立即失效）
        /// </summary>
        [HttpPost]
        public async Task<SysReportShareOutDto> Reset(ReportShareRequest request)
        {
            return await SysReportShareService.ResetAsync(request.ReportId);
        }
    }
}
