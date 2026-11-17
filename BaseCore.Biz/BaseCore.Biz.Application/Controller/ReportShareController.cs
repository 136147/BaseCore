using Microsoft.AspNetCore.Authorization;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 报表/看板分享链接的匿名入口：<c>/s/{token}</c> 打开的大屏页用它取数
    /// </summary>
    /// <remarks>
    /// <para>为什么可以匿名：分享本来就是「不登录也能看那块屏」的需求，令牌就是凭据。
    /// 令牌只解析出报表 Id 与归属租户，<b>不接受</b>前端传报表编码/主键（否则等于开了个匿名查任意报表的口子）。</para>
    /// <para>两个接口都只做只读取数；数据范围由分享记录上的租户决定，
    /// 不套用行/列权限规则（见 <see cref="ISysReportService.RunSharedAsync"/>）。</para>
    /// <para>SelfTest 的「接口权限码覆盖率」会跳过带 <c>[AllowAnonymous]</c> 的动作，所以这里不需要登记权限码；
    /// 不要为了「看起来统一」给它们加映射——加了反而是两层校验里更弱的那层。</para>
    /// </remarks>
    [AllowAnonymous]
    [ApiDescriptionSettings("报表服务", Tag = "报表分享", Description = "分享链接的匿名取数入口")]
    public class ReportShareController(ISysReportShareService SysReportShareService) : IDynamicApiController
    {
        /// <summary>
        /// 取报表定义 + 主数据集结果（大屏首屏与 60 秒刷新都调它）
        /// </summary>
        [AllowAnonymous]
        [HttpPost]
        public async Task<ReportShareRunResult> Run(ReportShareRunRequest request)
        {
            return await SysReportShareService.RunAsync(request);
        }

        /// <summary>
        /// 取画布组件绑定的数据集结果（看板里每个表格/图表组件单独取数）
        /// </summary>
        [AllowAnonymous]
        [HttpPost]
        public async Task<ReportShareDatasetResult> RunDataset(ReportShareDatasetRequest request)
        {
            return await SysReportShareService.RunDatasetAsync(request);
        }
    }
}
