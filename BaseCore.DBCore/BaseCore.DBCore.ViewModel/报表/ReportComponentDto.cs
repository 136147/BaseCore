using BaseCore.DBCore.Model;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 报表组件（看板设计器可复用模板）输出 Dto
    /// </summary>
    public class SysReportComponentOutDto : SysReportComponent
    {
    }

    /// <summary>
    /// 报表组件保存 Dto
    /// </summary>
    public class SysReportComponentSaveDto : SysReportComponent
    {
    }

    /// <summary>
    /// 报表组件查询 Dto
    /// </summary>
    public class SysReportComponentSearchDto : BaseSearch
    {
        /// <summary>组件类型过滤（可空 = 全部）</summary>
        public int? ComponentType { get; set; }
    }
}
