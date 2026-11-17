namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 报表组件库：看板设计器里可复用的「文本/表格/图表/参数/图片/分隔线」模板。
    /// </summary>
    /// <remarks>
    /// 和报表一样属于「管理面配置」，权限码按控制器名推导：<c>sys_report_component:list|add|upd|del</c>，
    /// 按钮在菜单种子里挂在「报表管理 → 报表列表」页签下（见 DBInit.Menus.cs）。
    /// 前端不需要单独的设计器页面：组件管理就在报表工作台里（新增/编辑/删除 + 保存为组件）。
    /// </remarks>
    [ApiDescriptionSettings("报表服务", Tag = "报表组件服务", Description = "看板设计器的可复用组件模板")]
    public class SysReportComponentController(ISysReportComponentService SysReportComponentService)
        : IBaseTController<SysReportComponentSaveDto, SysReportComponentOutDto, SysReportComponentSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysReportComponentService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysReportComponentOutDto> Get(IdRequest request)
        {
            return await SysReportComponentService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysReportComponentOutDto>> List(SysReportComponentSearchDto data)
        {
            return await SysReportComponentService.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysReportComponentSaveDto data)
        {
            return await SysReportComponentService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysReportComponentSaveDto data)
        {
            return await SysReportComponentService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysReportComponentSaveDto> data)
        {
            return await SysReportComponentService.UpdsAsync(data.Datas);
        }
    }
}
