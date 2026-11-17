using BaseCore.DBCore.Model;

namespace BaseCore.DBCore.ViewModel
{
    #region 数据集 DTO

    /// <summary>
    /// 报表数据集输出 Dto
    /// </summary>
    /// <remarks>
    /// 继承实体：<c>ApiSecret</c> 带 <c>[JsonIgnore]</c>，接口不会回传密文；
    /// 前端只能通过 <see cref="HasApiSecret"/> 判断「已配置/未配置」，编辑时留空即保持原值。
    /// </remarks>
    public class SysReportDatasetOutDto : SysReportDataset
    {
        /// <summary>
        /// 是否已配置认证密钥（只回布尔，不回内容）
        /// </summary>
        public bool HasApiSecret => !string.IsNullOrWhiteSpace(ApiSecret);
    }

    /// <summary>
    /// 报表数据集保存 Dto
    /// </summary>
    public class SysReportDatasetSaveDto : SysReportDataset
    {
        /// <summary>
        /// 认证密钥明文输入：新增可填，编辑留空表示不修改
        /// </summary>
        public string? ApiSecretInput { get; set; }
    }

    /// <summary>
    /// 报表数据集查询 Dto
    /// </summary>
    public class SysReportDatasetSearchDto : BaseSearch
    {
        /// <summary>
        /// 数据集类型过滤（可空 = 全部）
        /// </summary>
        public int? DatasetType { get; set; }
    }

    /// <summary>
    /// 报表数据集草稿预览 Dto：新增数据集时「先验证 SQL / 接口，后保存」用
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SysReportDatasetSaveDto"/> 的区别：不要编码/名称（草稿还没定名）、
    /// 只带执行需要的字段，行数与超时由服务端夹到很小的范围（预览不是取数）。
    /// </remarks>
    public class SysReportDatasetPreviewDto
    {
        /// <summary>
        /// 数据集类型：0 本地库 SQL / 1 外部库 SQL / 2 HTTP API
        /// </summary>
        public int DatasetType { get; set; }

        /// <summary>
        /// 外部库连接主键（仅 DatasetType = 1）
        /// </summary>
        public decimal? DataSourceId { get; set; }

        /// <summary>
        /// SQL 文本（仅 SQL 类型）
        /// </summary>
        public string? SqlText { get; set; }

        /// <summary>
        /// HTTP 接口配置 JSON（仅 DatasetType = 2）
        /// </summary>
        public string? ApiConfig { get; set; }

        /// <summary>
        /// HTTP 认证密钥明文（仅 DatasetType = 2，可为空）
        /// </summary>
        public string? ApiSecretInput { get; set; }

        /// <summary>
        /// 参数定义 JSON 数组（可为空 = 不带参数）
        /// </summary>
        public string? ParamDef { get; set; }

        /// <summary>
        /// 参数取值（与已保存数据集的试跑口径一致）
        /// </summary>
        public Dictionary<string, string?> Params { get; set; } = [];

        /// <summary>
        /// 预览行数（服务端夹到 1–200，默认 50）
        /// </summary>
        public int RowLimit { get; set; }

        /// <summary>
        /// 超时秒数（服务端夹到 1–60，默认 30）
        /// </summary>
        public int TimeoutSeconds { get; set; }
    }

    #endregion

    #region 报表 DTO

    /// <summary>
    /// 报表输出 Dto
    /// </summary>
    public class SysReportOutDto : SysReport
    {
        /// <summary>
        /// 数据集名称（列表联查展示用）
        /// </summary>
        public string? DatasetName { get; set; }

        /// <summary>
        /// 是否已发布（有菜单承载）
        /// </summary>
        public bool IsPublished => MenuId.HasValue && MenuId.Value > 0;
    }

    /// <summary>
    /// 报表保存 Dto
    /// </summary>
    public class SysReportSaveDto : SysReport
    {
    }

    /// <summary>
    /// 报表查询 Dto
    /// </summary>
    public class SysReportSearchDto : BaseSearch
    {
        /// <summary>
        /// 分类过滤
        /// </summary>
        public string? Category { get; set; }

        /// <summary>
        /// 布局模式过滤（可空 = 全部）
        /// </summary>
        public int? LayoutMode { get; set; }
    }

    #endregion

    #region 运行 DTO

    /// <summary>
    /// 报表运行（预览 / 导出）请求
    /// </summary>
    public class ReportRunRequest
    {
        /// <summary>
        /// 数据集 Id（直接试跑数据集时使用）
        /// </summary>
        public decimal DatasetId { get; set; }

        /// <summary>
        /// 报表 Id（有报表时按报表配置取数；与 DatasetId 二选一）
        /// </summary>
        public decimal? ReportId { get; set; }

        /// <summary>
        /// 参数值（参数名 → 值；多选可用逗号分隔）
        /// </summary>
        public Dictionary<string, string?> Params { get; set; } = [];

        /// <summary>
        /// 跨租户范围（仅平台身份 + plat_report:cross_tenant 且数据集/报表开启 CrossTenant 时有效；空 = 当前租户）
        /// </summary>
        public List<string>? TenantIds { get; set; }

        /// <summary>报表编码（发布到菜单后，运行页只有 Code，没有主键）</summary>
        public string? Code { get; set; }

        /// <summary>
        /// 页码（从 1 开始）
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 每页行数（小于等于 0 时用报表配置，硬上限 5000）
        /// </summary>
        public int PageSize { get; set; }

        /// <summary>
        /// 是否不分页（导出时用 true，仍受数据集 RowLimit 约束）
        /// </summary>
        public bool All { get; set; }

        /// <summary>
        /// 列筛选条件（结果列字段名 → 关键字）。
        /// SQL 数据集会拼进外层查询的 WHERE（<c>CAST(列 AS 文本) LIKE '%关键字%'</c>），
        /// 也就是**带条件重新查库**；HttpApi 数据集取回后在内存按同样语义过滤。
        /// 导出（ExportByCode / ExportPdfByCode / 打印模板）走同一个请求对象，条件自然生效。
        /// </summary>
        public Dictionary<string, string?> Filters { get; set; } = [];

        /// <summary>
        /// 列查询 / 快捷查询的结构化条件（按列配置的控件决定操作符）。
        /// 与 <see cref="Filters"/> 是「同一批条件的新写法」：Filters 只表达单值模糊匹配，
        /// 这里支持等值、下拉多值、日期区间、数字区间。两者会一起拼进 WHERE（AND）。
        /// </summary>
        public List<ReportFilterItem> FilterItems { get; set; } = [];

        /// <summary>
        /// 排序列（结果列字段名）；空 = 数据集原顺序。只接受字母/数字/下划线的安全标识符。
        /// </summary>
        public string? OrderBy { get; set; }

        /// <summary>
        /// 排序是否降序（<see cref="OrderBy"/> 为空时忽略）
        /// </summary>
        public bool Descending { get; set; }
    }

    /// <summary>
    /// 一条列查询 / 快捷查询条件（运行页按列控件的类型生成）
    /// </summary>
    /// <remarks>
    /// 操作符（<see cref="Operator"/>）只认这几个，服务端白名单之外的一律忽略：
    /// <list type="bullet">
    /// <item><c>contains</c>：文本包含（<c>%值%</c>）</item>
    /// <item><c>eq</c>：等值（下拉，忽略大小写；多值用逗号分隔 = IN）</item>
    /// <item><c>between</c>：日期区间（值是 ISO 日期，只给 start 或只给 end 也可以）</item>
    /// <item><c>numBetween</c>：数字区间</item>
    /// <item><c>numGte</c> / <c>numLte</c>：数字单边比较</item>
    /// </list>
    /// </remarks>
    public class ReportFilterItem
    {
        /// <summary>结果列字段名（只接受字母/数字/下划线，其余忽略）</summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>操作符（见类型注释；空 = contains）</summary>
        public string? Operator { get; set; }

        /// <summary>值（between / numBetween 时是区间起点）</summary>
        public string? Value { get; set; }

        /// <summary>区间终点（between / numBetween 用）</summary>
        public string? Value2 { get; set; }
    }

    /// <summary>按编码取报表的请求</summary>
    public class ReportCodeRequest
    {
        /// <summary>报表编码</summary>
        public string? Code { get; set; }
    }

    /// <summary>发布 / 取消发布的结果</summary>
    public class ReportActionResult
    {
        /// <summary>是否成功</summary>
        public bool Ok { get; set; }

        /// <summary>结果说明</summary>
        public string? Message { get; set; }
    }

    /// <summary>结果列</summary>
    public class ReportColumnOutDto
    {
        /// <summary>
        /// 字段名
        /// </summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>
        /// 显示名
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// 格式（数字/日期格式串，可空）
        /// </summary>
        public string? Format { get; set; }

        /// <summary>
        /// 是否数值列（前端右对齐/求和用）
        /// </summary>
        public bool IsNumeric { get; set; }
    }

    /// <summary>
    /// 报表运行结果
    /// </summary>
    /// <remarks>
    /// 统一用「列 + 二维数组行」：SQL 的 DataTable 与 HTTP 的 JSON 都能落到这个形状，
    /// 前端动态表格、导出 Excel、画布绑定都只认这一种结构。
    /// </remarks>
    public class ReportRunResult
    {
        /// <summary>
        /// 是否成功
        /// </summary>
        public bool Ok { get; set; }

        /// <summary>
        /// 失败说明（成功时可空）
        /// </summary>
        public string? Message { get; set; }

        /// <summary>
        /// 列定义
        /// </summary>
        public List<ReportColumnOutDto> Columns { get; set; } = [];

        /// <summary>
        /// 数据行（每行按 Columns 顺序取值）
        /// </summary>
        public List<List<object?>> Rows { get; set; } = [];

        /// <summary>
        /// 总行数（未截断时为实际行数；截断时表示「至少这么多」）
        /// </summary>
        public int Total { get; set; }

        /// <summary>
        /// 是否因 RowLimit 被截断
        /// </summary>
        public bool Truncated { get; set; }

        /// <summary>
        /// 耗时（毫秒）
        /// </summary>
        public long ElapsedMs { get; set; }

        /// <summary>
        /// 页码
        /// </summary>
        public int PageIndex { get; set; }

        /// <summary>
        /// 每页行数
        /// </summary>
        public int PageSize { get; set; }
    }

    #endregion

    #region 发布到菜单 / 表格列设置 DTO

    /// <summary>
    /// 发布到菜单的请求：可以自己选挂靠位置，不再写死挂在「报表列表」页签下
    /// </summary>
    /// <remarks>
    /// 为什么必须能选父菜单：报表发布页本身是一个页签（Type=Tab），把新页签挂在页签下面
    /// 会让父页签变成「有子节点的页签」，后台导航按页签打开页面时就打不开了。
    /// 所以默认挂在「报表管理」目录（Type=Menu）下，也允许用户挑别的目录。
    /// </remarks>
    public class ReportPublishRequest
    {
        /// <summary>报表主键</summary>
        public decimal Id { get; set; }

        /// <summary>挂靠的父菜单 Id（空 = 「报表管理」目录）</summary>
        public decimal? ParentMenuId { get; set; }

        /// <summary>菜单显示名（空 = 报表名）</summary>
        public string? MenuName { get; set; }

        /// <summary>菜单图标（空 = 默认图表图标）</summary>
        public string? Icon { get; set; }
    }

    /// <summary>
    /// 发布到菜单时可选的父菜单
    /// </summary>
    public class ReportMenuTargetDto
    {
        /// <summary>菜单主键</summary>
        public decimal Id { get; set; }

        /// <summary>上级 Id（0 = 一级导航）</summary>
        public decimal MstId { get; set; }

        /// <summary>菜单编码</summary>
        public string? Code { get; set; }

        /// <summary>菜单名称</summary>
        public string? Name { get; set; }

        /// <summary>类型（<see cref="SysMenuEnum"/>：0 目录 / 1 页签 / 2 按钮）</summary>
        public int Type { get; set; }

        /// <summary>页面地址</summary>
        public string? Path { get; set; }

        /// <summary>排序</summary>
        public int OrderNo { get; set; }

        /// <summary>层级（0 = 一级导航，1 = 其子目录），前端用来缩进</summary>
        public int Depth { get; set; }

        /// <summary>父级名称（前端拼「A / B」路径提示用）</summary>
        public string? ParentName { get; set; }
    }

    /// <summary>
    /// 表格报表的列定义（存 <c>SYS_REPORT.ColumnDef</c>）
    /// </summary>
    /// <remarks>
    /// 向导第二步「列设置」写这里：字段名固定来自查询结果，用户只改标题/宽度/对齐/格式/显隐/快捷查询，
    /// 所以不需要（也不应该）让用户手写 JSON。运行结果按这里的顺序与显隐重排，
    /// 没出现在定义里的新字段追加在末尾（SQL 后来加列不会静默丢数据）。
    /// </remarks>
    public class ReportColumnDef
    {
        /// <summary>字段名（查询结果列名）</summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>显示名（空 = 用字段名）</summary>
        public string? Label { get; set; }

        /// <summary>列宽（像素，空 = 自适应）</summary>
        public int? Width { get; set; }

        /// <summary>对齐：left / center / right（空 = 数值右对齐、文本左对齐）</summary>
        public string? Align { get; set; }

        /// <summary>格式：date / datetime / number / money / percent（空 = 原样）</summary>
        public string? Format { get; set; }

        /// <summary>是否显示（默认显示）</summary>
        public bool Visible { get; set; } = true;

        /// <summary>
        /// 是否放进快捷查询条（历史字段，等同 <see cref="QuickQuery"/>；新配置写 QuickQuery）
        /// </summary>
        public bool Quick { get; set; }

        /// <summary>是否放进「快捷查询」条（网格上方那排控件；表头下的查询行由 <see cref="QueryMode"/> 决定）</summary>
        public bool QuickQuery { get; set; }

        /// <summary>
        /// 列查询（表头下面的查询行）用的控件：text / number / select / date / dateRange（空 = text）
        /// </summary>
        public string? QueryMode { get; set; }

        /// <summary>
        /// 下拉候选（QueryMode = select 且没配字典时用）：<c>值=显示名</c>，逗号或换行分隔
        /// </summary>
        public string? QueryOptions { get; set; }

        /// <summary>下拉候选的数据字典编码（QueryMode = select 时优先于 <see cref="QueryOptions"/>）</summary>
        public string? DictCode { get; set; }

        /// <summary>快捷查询的时间列默认范围（见 <c>UiDateRange</c>；空 = 无）</summary>
        public string? QuickRange { get; set; }

        /// <summary>排序（小的在前；空/相同按字段原顺序）</summary>
        public int Sort { get; set; }
    }

    #endregion

    #region 配置模型（JSON 反序列化）

    /// <summary>
    /// 报表参数定义（数据集 / 报表的 ParamDef JSON 元素）
    /// </summary>
    public class ReportParamDef
    {
        /// <summary>
        /// 参数名（SQL 里写 @Name，HTTP 里写 {{Name}}）
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 显示名
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// 类型（见 <see cref="ReportParamTypeEnum"/>）
        /// </summary>
        public int Type { get; set; }

        /// <summary>
        /// 是否必填
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// 默认值
        /// </summary>
        public string? DefaultValue { get; set; }

        /// <summary>
        /// 下拉选项（Type = Select / MultiSelect 时使用）
        /// </summary>
        public List<ReportOptionDef>? Options { get; set; }

        /// <summary>
        /// 结束日期参数的参数名：非空表示这是一个「日期区间」的开始，界面上合并成一个
        /// 「范围预设 + 开始日期 ~ 结束日期」的控件，两个值一起提交（<see cref="Name"/> 与它）。
        /// 只对 <see cref="ReportParamTypeEnum.Date"/> / <see cref="ReportParamTypeEnum.DateTime"/> 有意义。
        /// </summary>
        public string? EndName { get; set; }

        /// <summary>
        /// 时间区间的默认范围编码（见 <c>UiDateRange</c>：today/last7/halfmonth/lastmonth/halfyear/year/month/thisyear/lastyear/firsthalf/secondhalf）。
        /// 为空时：配了 <see cref="EndName"/> 默认「近 7 天」，没配就保持原样（不预置）。
        /// </summary>
        public string? QuickRange { get; set; }
    }

    /// <summary>
    /// 下拉选项
    /// </summary>
    public class ReportOptionDef
    {
        /// <summary>
        /// 提交值
        /// </summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>
        /// 显示名
        /// </summary>
        public string? Label { get; set; }
    }

    /// <summary>
    /// 结果字段定义（FieldDef JSON 元素）
    /// </summary>
    public class ReportFieldDef
    {
        /// <summary>
        /// 字段名
        /// </summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>
        /// 显示名
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// 格式串（数字/日期）
        /// </summary>
        public string? Format { get; set; }

        /// <summary>
        /// 对齐（left / center / right）
        /// </summary>
        public string? Align { get; set; }

        /// <summary>
        /// 是否汇总列
        /// </summary>
        public bool Summary { get; set; }

        /// <summary>
        /// 是否隐藏
        /// </summary>
        public bool Hidden { get; set; }
    }

    /// <summary>
    /// HTTP 数据集配置（ApiConfig JSON）
    /// </summary>
    public class ReportHttpConfig
    {
        /// <summary>
        /// 请求地址（仅 http/https；支持 {{参数}} 占位）
        /// </summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// 请求方法（GET / POST）
        /// </summary>
        public string Method { get; set; } = "GET";

        /// <summary>
        /// 静态请求头
        /// </summary>
        public Dictionary<string, string> Headers { get; set; } = [];

        /// <summary>
        /// 请求体（POST；支持 {{参数}} 占位）
        /// </summary>
        public string? Body { get; set; }

        /// <summary>
        /// 认证方式（见 <see cref="ReportApiAuthTypeEnum"/>）
        /// </summary>
        public int AuthType { get; set; }

        /// <summary>
        /// 自定义认证头名称（AuthType = Header 时使用）
        /// </summary>
        public string? AuthHeaderName { get; set; }

        /// <summary>
        /// 返回 JSON 中数据数组的位置（如 <c>data.rows</c>；空 = 根节点即数组）
        /// </summary>
        public string? DataPath { get; set; }

        /// <summary>
        /// 字段映射（返回对象属性 → 报表字段），为空时按返回对象的键直接生成列
        /// </summary>
        public List<ReportHttpFieldMap> Fields { get; set; } = [];

        /// <summary>
        /// 最多读取的返回字符数（默认 5MB，超限失败）
        /// </summary>
        public int MaxResponseBytes { get; set; } = 5 * 1024 * 1024;
    }

    /// <summary>
    /// HTTP 字段映射
    /// </summary>
    public class ReportHttpFieldMap
    {
        /// <summary>
        /// 返回 JSON 里的属性名（支持 a.b 取嵌套）
        /// </summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>
        /// 报表字段名
        /// </summary>
        public string Target { get; set; } = string.Empty;

        /// <summary>
        /// 显示名
        /// </summary>
        public string? Label { get; set; }
    }

    /// <summary>
    /// 报表打印请求：按报表编码查数，套用打印模板投递一条打印任务
    /// </summary>
    /// <remarks>
    /// 打印动作在打印服务页面（BaseCore.PrintHost <c>/print</c>）由人确认，
    /// 这里只负责「按模板参数结构把查询结果装成任务」。模板里的 table 元素用
    /// <c>source = "items"</c>（或 <c>rows</c>）即可绑定到报表数据行。
    /// </remarks>
    public class ReportPrintRequest
    {
        /// <summary>报表编码</summary>
        public string? Code { get; set; }

        /// <summary>打印模板编码（空 = 用报表上绑定的 PrintTemplateId）</summary>
        public string? TemplateCode { get; set; }

        /// <summary>报表参数</summary>
        public Dictionary<string, string?>? Params { get; set; }

        /// <summary>跨租户范围（仅平台身份 + 报表开启跨租户时生效）</summary>
        public List<string>? TenantIds { get; set; }

        /// <summary>打印份数（1–99）</summary>
        public int Copies { get; set; } = 1;

        /// <summary>列筛选条件（与运行页表格上填的一致；空 = 不筛）</summary>
        public Dictionary<string, string?>? Filters { get; set; }

        /// <summary>排序列（结果列字段名）</summary>
        public string? OrderBy { get; set; }

        /// <summary>是否降序</summary>
        public bool Descending { get; set; }
    }

    #endregion
}
