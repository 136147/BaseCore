namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 报表数据集服务
    /// </summary>
    /// <remarks>
    /// 数据集是报表的取数定义：本地库 SQL、外部库 SQL（挂 SYS_DB_CONNECTION）、HTTP / API。
    /// SQL 只允许单条 SELECT / WITH，服务层用只读事务 + 行数上限执行；
    /// HTTP 配置里的密钥加密落库，读接口只回 <c>HasApiSecret</c>。
    /// 跨租户试跑单独一个入口，权限码挂在 <c>plat_report:cross_tenant</c>。
    /// </remarks>
    [ApiDescriptionSettings("报表服务", Tag = "报表数据集服务", Description = "报表数据集（SQL / 外部库 / HTTP）")]
    public class SysReportDatasetController(ISysReportDatasetService SysReportDatasetService)
        : IBaseTController<SysReportDatasetSaveDto, SysReportDatasetOutDto, SysReportDatasetSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysReportDatasetService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysReportDatasetOutDto> Get(IdRequest request)
        {
            return await SysReportDatasetService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysReportDatasetOutDto>> List(SysReportDatasetSearchDto data)
        {
            return await SysReportDatasetService.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysReportDatasetSaveDto data)
        {
            return await SysReportDatasetService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysReportDatasetSaveDto data)
        {
            return await SysReportDatasetService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysReportDatasetSaveDto> data)
        {
            return await SysReportDatasetService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 草稿预览：数据集还没保存也能先验证 SQL / 接口配置，并取回样本列
        /// </summary>
        /// <remarks>
        /// 新增数据集弹窗的第一步「验证」调这个：不落库，只跑一次抽样只读查询
        /// （行数 ≤200、超时 ≤60 秒、关跨租户），失败时 <c>Message</c> 里就是可直接展示的原因。
        /// </remarks>
        /// <param name="data">草稿参数（类型 / SQL 或接口配置 / 参数取值 / 行数与超时）</param>
        [HttpPost]
        public async Task<ReportRunResult> Preview(SysReportDatasetPreviewDto data)
        {
            return await SysReportDatasetService.PreviewAsync(data);
        }

        /// <summary>
        /// 试跑（当前租户范围）
        /// </summary>
        /// <param name="request">数据集主键 + 参数 + 分页</param>
        [HttpPost]
        public async Task<ReportRunResult> Test(ReportRunRequest request)
        {
            return await SysReportDatasetService.TestAsync(request.DatasetId, request);
        }

        /// <summary>
        /// 跨租户试跑（仅平台管理员，数据集需开启跨租户）
        /// </summary>
        /// <param name="request">数据集主键 + 参数 + 租户范围 + 分页</param>
        [HttpPost]
        public async Task<ReportRunResult> TestCrossTenant(ReportRunRequest request)
        {
            return await SysReportDatasetService.TestCrossTenantAsync(request.DatasetId, request);
        }
    }
}
