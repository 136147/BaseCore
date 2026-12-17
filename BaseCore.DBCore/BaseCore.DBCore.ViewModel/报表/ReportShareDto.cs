namespace BaseCore.DBCore.ViewModel
{
    #region 分享管理 DTO

    /// <summary>
    /// 报表分享输出 Dto（管理端：拿到「固定地址」去复制）
    /// </summary>
    public class SysReportShareOutDto
    {
        /// <summary>
        /// 报表 Id
        /// </summary>
        public decimal ReportId { get; set; }

        /// <summary>
        /// 报表编码（界面展示用）
        /// </summary>
        public string? ReportCode { get; set; }

        /// <summary>
        /// 报表名称
        /// </summary>
        public string? ReportName { get; set; }

        /// <summary>
        /// 布局模式（0 表格 / 1 画布看板），界面提示「分享出去看到的是什么」
        /// </summary>
        public int LayoutMode { get; set; }

        /// <summary>
        /// 分享令牌
        /// </summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// 完整分享地址（报表服务站点 + <c>/s/{token}</c>）
        /// </summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// 是否启用（停用后链接打开提示「分享已停用」）
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 访问次数
        /// </summary>
        public int AccessCount { get; set; }

        /// <summary>
        /// 最近访问时间
        /// </summary>
        public DateTime? LastAccessTime { get; set; }

        /// <summary>
        /// 过期时间（<c>null</c> = 永不过期）
        /// </summary>
        public DateTime? ExpiresTime { get; set; }

        /// <summary>
        /// 是否已过期（界面据此把状态显示成「已过期」）
        /// </summary>
        public bool Expired { get; set; }

        /// <summary>
        /// 还剩几天到期（<c>null</c> = 永不过期；<c>0</c> = 今天到期；负数 = 已过期）
        /// </summary>
        public int? RemainingDays { get; set; }
    }

    /// <summary>
    /// 分享管理入参（按报表主键）
    /// </summary>
    public class ReportShareRequest
    {
        /// <summary>
        /// 报表 Id
        /// </summary>
        public decimal ReportId { get; set; }

        /// <summary>
        /// 启用/停用（<c>SetEnabled</c> 用；其它动作忽略）
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 有效天数（<c>Ensure</c> / <c>SetExpiry</c> 用）：0 = 永不过期，缺省 30 天，上限 3650
        /// </summary>
        public int ExpiresDays { get; set; } = SysReportShareDefaults.ExpiresDays;
    }

    /// <summary>
    /// 分享链接的默认口径（前后端共用：新建 30 天、上限 10 年）
    /// </summary>
    public static class SysReportShareDefaults
    {
        /// <summary>新建分享链接的有效天数</summary>
        public const int ExpiresDays = 30;

        /// <summary>有效天数上限（约 10 年，给「长期挂屏」留余量）</summary>
        public const int MaxExpiresDays = 3650;
    }

    #endregion

    #region 匿名访问 DTO

    /// <summary>
    /// 匿名运行报表的入参：只认令牌，报表由服务端按令牌解析
    /// </summary>
    public class ReportShareRunRequest
    {
        /// <summary>
        /// 分享令牌（<c>/s/{token}</c> 里的那段）
        /// </summary>
        public string? Token { get; set; }

        /// <summary>
        /// 参数值（参数名 → 值）
        /// </summary>
        public Dictionary<string, string?> Params { get; set; } = [];

        /// <summary>
        /// 是否不分页（大屏默认全量，仍受数据集 RowLimit 约束）
        /// </summary>
        public bool All { get; set; } = true;

        /// <summary>
        /// 页码
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 每页行数
        /// </summary>
        public int PageSize { get; set; }
    }

    /// <summary>
    /// 匿名运行报表的结果：报表定义（标题/版式/画布 JSON）+ 主数据集结果
    /// </summary>
    public class ReportShareRunResult
    {
        /// <summary>
        /// 是否成功
        /// </summary>
        public bool Ok { get; set; }

        /// <summary>
        /// 失败说明（链接无效 / 已停用 / 报表被删）
        /// </summary>
        public string? Message { get; set; }

        /// <summary>
        /// 报表定义（只下发渲染需要的字段，行/列权限规则不下发）
        /// </summary>
        public SysReportShareReportDto? Report { get; set; }

        /// <summary>
        /// 主数据集运行结果
        /// </summary>
        public ReportRunResult? Result { get; set; }
    }

    /// <summary>
    /// 匿名运行画布组件数据集的结果（看板里的表格/图表组件各自绑数据集）
    /// </summary>
    public class ReportShareDatasetResult
    {
        /// <summary>
        /// 是否成功
        /// </summary>
        public bool Ok { get; set; }

        /// <summary>
        /// 失败说明
        /// </summary>
        public string? Message { get; set; }

        /// <summary>
        /// 数据集运行结果
        /// </summary>
        public ReportRunResult? Result { get; set; }
    }

    /// <summary>
    /// 匿名运行画布组件的入参
    /// </summary>
    public class ReportShareDatasetRequest
    {
        /// <summary>
        /// 分享令牌
        /// </summary>
        public string? Token { get; set; }

        /// <summary>
        /// 数据集编码（画布组件 <c>props.datasetCode</c>）
        /// </summary>
        public string? Code { get; set; }
    }

    /// <summary>
    /// 分享页拿到的报表定义（只读，不含权限规则与凭据）
    /// </summary>
    public class SysReportShareReportDto
    {
        /// <summary>
        /// 报表 Id
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 编码
        /// </summary>
        public string? Code { get; set; }

        /// <summary>
        /// 名称（大屏标题）
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 类别（大屏副标题）
        /// </summary>
        public string? Category { get; set; }

        /// <summary>
        /// 布局模式（0 表格 / 1 画布看板）
        /// </summary>
        public int LayoutMode { get; set; }

        /// <summary>
        /// 列定义 JSON（表格列标题/宽度/格式）
        /// </summary>
        public string? ColumnDef { get; set; }

        /// <summary>
        /// 画布定义 JSON（<c>CanvasDef</c>）
        /// </summary>
        public string? CanvasDef { get; set; }

        /// <summary>
        /// 背景定义 JSON（<c>BackgroundDef</c>）：匿名分享的大屏也要按报表自己的背景渲染
        /// </summary>
        public string? BackgroundDef { get; set; }

        /// <summary>
        /// 图表定义 JSON（历史字段；「图表」类型已取消，保留是为了老数据能照旧打开）
        /// </summary>
        public string? ChartDef { get; set; }

        /// <summary>
        /// 每页行数
        /// </summary>
        public int PageSize { get; set; }
    }

    #endregion
}
