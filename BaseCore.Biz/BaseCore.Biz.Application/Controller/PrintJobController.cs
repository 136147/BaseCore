namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 打印任务（外部调用入口 + 打印服务页面的任务流转）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 外部系统调 <see cref="Invoke"/>：传「模板文件编号（模板编码）+ 打印参数」，只落一条「待打印」任务，
    /// <b>不在服务端直接出纸</b>——打印服务页面（BaseCore.PrintHost <c>/print</c>）轮询 <see cref="Pending"/>，
    /// 认领后弹出预览窗口，用户点「打印」才真正送到打印机。这是「调用接口后弹出打印界面预览窗口确定打印」的落点：
    /// 浏览器打印必须由人确认，服务端也拿不到桌面的打印机。
    /// </para>
    /// <para>
    /// 外部调用鉴权用接口令牌（系统管理 → 接口令牌，范围勾「定时任务 · 全部业务接口」即含 <c>job:*</c>），
    /// 令牌调用在 JwtHandler 里直接放行、不参与权限码校验；下面登记的码是给登录态人工调试兜底的。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "打印任务", Description = "外部打印调用与打印任务流转")]
    public class PrintJobController(ISysPrintTaskService ISysPrintTaskService) : IDynamicApiController
    {
        /// <summary>
        /// 外部调用：投递一次打印（传模板编码 + 参数，返回任务信息）
        /// </summary>
        [HttpPost]
        public async Task<PrintInvokeResult> Invoke(PrintInvokeRequest data)
        {
            return await ISysPrintTaskService.InvokeAsync(data);
        }

        /// <summary>
        /// 外部调用：批量投递打印（多个模板 × 每个模板多组数据，一个数据组落一条待打印任务）
        /// </summary>
        /// <remarks>
        /// 与 <see cref="Invoke"/> 同一套校验/幂等/审计，只是把「模板 × 数据组」展开成多条任务；
        /// 打印服务页面会按顺序逐条弹出预览，用户点一次「打印」出一份。
        /// </remarks>
        [HttpPost]
        public async Task<PrintInvokeBatchResult> InvokeBatch(PrintInvokeBatchRequest data)
        {
            return await ISysPrintTaskService.InvokeBatchAsync(data);
        }

        /// <summary>
        /// 分页数据（打印任务历史）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysPrintTaskOutDto>> List(SysPrintTaskSearchDto data)
        {
            return await ISysPrintTaskService.GetPageListAsync(data);
        }

        /// <summary>
        /// 待打印任务（打印服务页面轮询；只返回状态 0）
        /// </summary>
        [HttpPost]
        public async Task<List<SysPrintTaskOutDto>> Pending()
        {
            return await ISysPrintTaskService.GetPendingAsync();
        }

        /// <summary>
        /// 认领任务（0 → 1）；被别的标签页抢先时返回 null
        /// </summary>
        [HttpPost]
        public async Task<SysPrintTaskOutDto?> Claim(PrintTaskRequest data)
        {
            return await ISysPrintTaskService.ClaimAsync(data.Id);
        }

        /// <summary>
        /// 回执打印结果（成功 → 已打印，失败 → 失败）
        /// </summary>
        [HttpPost]
        public async Task<bool> Complete(PrintTaskCompleteRequest data)
        {
            return await ISysPrintTaskService.CompleteAsync(data);
        }

        /// <summary>
        /// 取消打印（用户在预览窗口点取消）
        /// </summary>
        [HttpPost]
        public async Task<bool> Cancel(PrintTaskRequest data)
        {
            return await ISysPrintTaskService.CancelAsync(data.Id);
        }
    }
}
