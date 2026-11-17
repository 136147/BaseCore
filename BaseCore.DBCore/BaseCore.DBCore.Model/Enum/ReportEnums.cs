using System.ComponentModel;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 报表数据集类型
    /// </summary>
    public enum ReportDatasetTypeEnum
    {
        /// <summary>
        /// 本地库 SQL（当前租户库）
        /// </summary>
        [Description("本地库 SQL")]
        LocalSql = 0,

        /// <summary>
        /// 外部库 SQL（SYS_DB_CONNECTION）
        /// </summary>
        [Description("外部库 SQL")]
        ExternalSql = 1,

        /// <summary>
        /// HTTP API（JSON 返回）
        /// </summary>
        [Description("HTTP API")]
        HttpApi = 2
    }

    /// <summary>
    /// 报表布局模式（字典 REPORT_LAYOUT_MODE）
    /// <para>
    /// 只有两类：**表格**（报表，跑 SQL 出明细，可带参数查询、可导出）与**自由画布**（看板，自由编排、
    /// 可挂大屏）。改这里的 Description 等于改字典文案，重启后
    /// EnsureAllTenantEnumDictionaries 会把存量字典项的名字一起校正。
    /// </para>
    /// <para>
    /// <b>「图表(1)」「类 Excel(3)」都已取消（2026-11）</b>：图表从来没有可用的设计入口
    /// （<c>ChartDef</c> 没有任何界面能写）；类 Excel 那套单元格模板用起来一堆问题（合并/汇总/字段绑定都别扭），
    /// 已连同设计器、渲染组件、字典项一起删除。枚举现在按 0、1 顺序编号，以后再加类型就往 2 排；
    /// 存量数据的 2 由 <c>DBInit</c> 启动期改成 1（连同字典项的 value），1/3 那批旧报表直接清掉，
    /// 样例数据按新版本号整批重建。
    /// </para>
    /// </summary>
    public enum ReportLayoutModeEnum
    {
        /// <summary>
        /// 表格
        /// </summary>
        [Description("报表（表格）")]
        Table = 0,

        /// <summary>
        /// 自由布局画布
        /// </summary>
        [Description("看板（画布）")]
        Canvas = 1
    }

    /// <summary>
    /// 报表参数类型
    /// </summary>
    public enum ReportParamTypeEnum
    {
        /// <summary>
        /// 文本
        /// </summary>
        [Description("文本")]
        Text = 0,

        /// <summary>
        /// 整数
        /// </summary>
        [Description("整数")]
        Int = 1,

        /// <summary>
        /// 小数
        /// </summary>
        [Description("小数")]
        Decimal = 2,

        /// <summary>
        /// 日期
        /// </summary>
        [Description("日期")]
        Date = 3,

        /// <summary>
        /// 日期时间
        /// </summary>
        [Description("日期时间")]
        DateTime = 4,

        /// <summary>
        /// 下拉单选
        /// </summary>
        [Description("下拉单选")]
        Select = 5,

        /// <summary>
        /// 下拉多选
        /// </summary>
        [Description("下拉多选")]
        MultiSelect = 6,

        /// <summary>
        /// 布尔
        /// </summary>
        [Description("布尔")]
        Boolean = 7
    }

    /// <summary>
    /// HTTP 数据集的认证方式
    /// </summary>
    public enum ReportApiAuthTypeEnum
    {
        /// <summary>
        /// 无认证
        /// </summary>
        [Description("无")]
        None = 0,

        /// <summary>
        /// Bearer 令牌
        /// </summary>
        [Description("Bearer")]
        Bearer = 1,

        /// <summary>
        /// Basic（用户名:密码）
        /// </summary>
        [Description("Basic")]
        Basic = 2,

        /// <summary>
        /// 自定义请求头
        /// </summary>
        [Description("自定义请求头")]
        Header = 3
    }
}
