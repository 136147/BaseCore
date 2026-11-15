using SqlSugar;
using System;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 打印模板（.rtpf）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 模板正文以 <c>.rtpf</c>（BaseCore Report Template File，JSON）存在 <see cref="Content"/> 列里，
    /// 同时把同一份字节上传到文件服务（<c>bizType = print-template</c>），
    /// <see cref="FileKey"/> 指向文件管理里的那份文件——「统一用文件管理上传下载」的要求落在这里：
    /// 模板列表页可以下载原始 .rtpf，PrintHost 拉模板时也优先取文件流（取不到再退回列里的正文）。
    /// </para>
    /// <para>
    /// 设计器（BaseCore.PrintHost 的 /design 页）只认 JSON 结构，服务端不解析内容，改结构不需要改库。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_PRINT_TEMPLATE", IsCreateTableFiledSort = true)]
    public class SysPrintTemplate : BaseCode
    {
        /// <summary>
        /// 业务分类（自由文本：销售/仓储/财务…，用于模板列表筛选）
        /// </summary>
        [SugarColumn(ColumnDescription = "业务分类", IsNullable = true, Length = 50)]
        public string? Category { get; set; }

        /// <summary>
        /// 展示标题（Name 只有 20 字符，标题可能更长）
        /// </summary>
        [SugarColumn(ColumnDescription = "展示标题", IsNullable = true, Length = 100)]
        public string? Title { get; set; }

        /// <summary>
        /// 参数定义（JSON 数组，每项 name/label/type/default/required）
        /// </summary>
        /// <remarks>打印前按这份定义弹窗收集参数；外部调用直接传参时按 name 匹配。</remarks>
        [SugarColumn(ColumnDescription = "参数定义", IsNullable = true, ColumnDataType = "text")]
        public string? ParamsDef { get; set; }

        /// <summary>
        /// 模板正文（.rtpf JSON）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板正文", IsNullable = true, ColumnDataType = "text")]
        public string? Content { get; set; }

        /// <summary>
        /// 文件管理里的文件主键（SYS_FILE.Id，0 = 未上传）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板文件ID", IsNullable = true)]
        public decimal FileId { get; set; }

        /// <summary>
        /// 文件管理的对象键（<c>/api/File/Stream?fileKey=</c> 用）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板文件键", IsNullable = true, Length = 300)]
        public string? FileKey { get; set; }

        /// <summary>
        /// 模板文件字节数
        /// </summary>
        [SugarColumn(ColumnDescription = "文件大小", IsNullable = true)]
        public int FileSize { get; set; }

        /// <summary>
        /// 版本号（每次保存 +1，外部调用回传「打的哪一版」）
        /// </summary>
        [SugarColumn(ColumnDescription = "版本号", IsNullable = true)]
        public int Version { get; set; } = 1;

        /// <summary>
        /// 模板类型（0 网页打印 / 1 蓝牙打印，见 <see cref="SysPrintTemplateType"/>）
        /// </summary>
        /// <remarks>
        /// 网页模板走浏览器打印（.rtpf → HTML → window.print）；
        /// 蓝牙模板走 CPCL 指令（.rtpf → CPCL → Web Bluetooth 直连标签机），
        /// 两者共用同一套 .rtpf 正文，类型只决定「打印出口」。
        /// </remarks>
        [SugarColumn(ColumnDescription = "模板类型", IsNullable = true)]
        public int TemplateType { get; set; } = SysPrintTemplateType.Web;

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 打印模板类型
    /// </summary>
    /// <remarks>
    /// 存 int（库列 <c>templatetype</c>，老库由 DBInit.Schema 自愈补默认 0）。
    /// 新增类型时：这里加常量 + <see cref="Text(int)"/> 加分支，
    /// PrintHost 的 designer.js / print-page.js 与 CPCL 转换各加一处分支。
    /// </remarks>
    public static class SysPrintTemplateType
    {
        /// <summary>网页打印（PC 浏览器打印，默认）</summary>
        public const int Web = 0;

        /// <summary>蓝牙打印（CPCL 指令直连蓝牙标签机）</summary>
        public const int Bluetooth = 1;

        /// <summary>类型文案（界面/日志用）</summary>
        public static string Text(int type) => type switch
        {
            Bluetooth => "蓝牙打印",
            _ => "网页打印"
        };
    }

    /// <summary>
    /// 打印任务（外部接口投递 → 打印服务页面认领 → 用户确认打印）
    /// </summary>
    /// <remarks>
    /// 状态流转：0 待打印 → 1 已认领（页面已弹出预览窗口）→ 2 已打印；
    /// 3 已取消（用户点「取消打印」）、4 失败（渲染/打印异常，FailureMessage 记原因）。
    /// 认领用「带 Status=0 条件的 UPDATE」抢占，多标签页/多实例不会重复弹窗。
    /// </remarks>
    [SugarTable("SYS_PRINT_TASK", IsCreateTableFiledSort = true)]
    public class SysPrintTask : BaseEntity
    {
        /// <summary>
        /// 任务编号（外部调用方可不传，服务端生成；传了按「同租户 + 同编号」幂等）
        /// </summary>
        [SugarColumn(ColumnDescription = "任务编号", IsNullable = true, Length = 40)]
        public string? TaskNo { get; set; }

        /// <summary>
        /// 模板主键
        /// </summary>
        [SugarColumn(ColumnDescription = "模板ID")]
        public decimal TemplateId { get; set; }

        /// <summary>
        /// 模板编码（模板可能已被删，日志留编码便于复盘）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板编码", IsNullable = true, Length = 20)]
        public string? TemplateCode { get; set; }

        /// <summary>
        /// 模板标题
        /// </summary>
        [SugarColumn(ColumnDescription = "模板标题", IsNullable = true, Length = 100)]
        public string? TemplateTitle { get; set; }

        /// <summary>
        /// 打印参数（JSON 对象）
        /// </summary>
        [SugarColumn(ColumnDescription = "打印参数", IsNullable = true, ColumnDataType = "text")]
        public string? Params { get; set; }

        /// <summary>
        /// 打印份数
        /// </summary>
        [SugarColumn(ColumnDescription = "打印份数", IsNullable = true)]
        public int Copies { get; set; } = 1;

        /// <summary>
        /// 状态（见 <see cref="SysPrintTaskStatus"/>）
        /// </summary>
        [SugarColumn(ColumnDescription = "状态", IsNullable = true)]
        public int Status { get; set; }

        /// <summary>
        /// 来源（外部系统标识，调用方自填）
        /// </summary>
        [SugarColumn(ColumnDescription = "来源", IsNullable = true, Length = 50)]
        public string? Source { get; set; }

        /// <summary>
        /// 调用方 IP
        /// </summary>
        [SugarColumn(ColumnDescription = "调用方IP", IsNullable = true, Length = 64)]
        public string? RequestIp { get; set; }

        /// <summary>
        /// 认领人（打印服务页面上的登录账号）
        /// </summary>
        [SugarColumn(ColumnDescription = "认领人", IsNullable = true, Length = 50)]
        public string? ClaimedBy { get; set; }

        /// <summary>
        /// 认领时间
        /// </summary>
        [SugarColumn(ColumnDescription = "认领时间", IsNullable = true)]
        public DateTime? ClaimedTime { get; set; }

        /// <summary>
        /// 打印完成时间
        /// </summary>
        [SugarColumn(ColumnDescription = "打印时间", IsNullable = true)]
        public DateTime? PrintedTime { get; set; }

        /// <summary>
        /// 结果说明（成功/失败原因）
        /// </summary>
        [SugarColumn(ColumnDescription = "结果说明", IsNullable = true, Length = 500)]
        public string? Message { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 打印任务状态
    /// </summary>
    public static class SysPrintTaskStatus
    {
        /// <summary>待打印（外部接口刚投递）</summary>
        public const int Pending = 0;

        /// <summary>已认领（打印服务页面已弹出预览窗口）</summary>
        public const int Claimed = 1;

        /// <summary>已打印</summary>
        public const int Printed = 2;

        /// <summary>已取消（用户在预览窗口点取消）</summary>
        public const int Canceled = 3;

        /// <summary>失败</summary>
        public const int Failed = 4;

        /// <summary>状态文案（界面/日志用）</summary>
        public static string Text(int status) => status switch
        {
            Pending => "待打印",
            Claimed => "已认领",
            Printed => "已打印",
            Canceled => "已取消",
            Failed => "失败",
            _ => status.ToString()
        };
    }
}
