using BaseCore.DBCore.Model;
using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 打印模板-保存Dto
    /// </summary>
    /// <remarks>
    /// 主键是雪花 decimal（19 位），浏览器 <c>Number</c> 只有 53 位有效位，JS 侧一律按字符串传；
    /// <see cref="JsonNumberHandling.AllowReadingFromString"/> 让字符串也能绑到 decimal 上。
    /// </remarks>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class SysPrintTemplateSaveDto : BaseCode
    {
        /// <summary>业务分类</summary>
        public string? Category { get; set; }

        /// <summary>展示标题</summary>
        public string? Title { get; set; }

        /// <summary>参数定义（JSON 数组）</summary>
        public string? ParamsDef { get; set; }

        /// <summary>模板正文（.rtpf JSON）</summary>
        /// <remarks>保存时会把这份正文同名上传到文件管理（bizType = print-template），并把对象键回写到实体。</remarks>
        public string? Content { get; set; }

        /// <summary>备注</summary>
        public string? Remark { get; set; }

        /// <summary>
        /// 模板类型（0 网页打印 / 1 蓝牙打印，见 SysPrintTemplateType）
        /// </summary>
        /// <remarks>不传按网页打印落库；蓝牙类型的设计器输出 CPCL 指令。</remarks>
        public int TemplateType { get; set; }
    }

    /// <summary>
    /// 打印模板-输出Dto
    /// </summary>
    /// <remarks>契约测试要求 *OutDto 继承同名实体，这里只补界面用的文案列。</remarks>
    public class SysPrintTemplateOutDto : SysPrintTemplate
    {
        /// <summary>文件访问地址（文件服务不可用时为空，不影响正文）</summary>
        public string? FileUrl { get; set; }

        /// <summary>模板类型文案（网页打印 / 蓝牙打印），网格直接用 "templateTypeText|类型" 出列</summary>
        public string TemplateTypeText => SysPrintTemplateType.Text(TemplateType);

        /// <summary>
        /// 归属租户显示名（平台「运维管理 → 打印模板」跨租户总览用；由 <c>TenantScopeLabels</c> 回填，不落库）
        /// </summary>
        public string? TenantName { get; set; }
    }

    /// <summary>
    /// 打印模板-查询参数
    /// </summary>
    public class SysPrintTemplateSearchDto : BaseSearch
    {
        /// <summary>模板编码（模糊）</summary>
        public string? Code { get; set; }

        /// <summary>模板名称（模糊）</summary>
        public string? Name { get; set; }

        /// <summary>业务分类</summary>
        public string? Category { get; set; }

        /// <summary>全局关键字（编码/名称/标题/分类 任一包含）</summary>
        public string? Keyword { get; set; }

        /// <summary>模板类型（null = 全部；0 网页打印 / 1 蓝牙打印）</summary>
        public int? TemplateType { get; set; }
    }

    /// <summary>
    /// 打印任务-输出Dto
    /// </summary>
    public class SysPrintTaskOutDto : SysPrintTask
    {
        /// <summary>状态文案</summary>
        public string? StatusText { get; set; }
    }

    /// <summary>
    /// 打印任务-查询参数
    /// </summary>
    public class SysPrintTaskSearchDto : BaseSearch
    {
        /// <summary>模板编码</summary>
        public string? TemplateCode { get; set; }

        /// <summary>状态（null = 全部）</summary>
        public int? Status { get; set; }

        /// <summary>任务编号 / 来源（模糊）</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>
    /// 外部打印调用请求（POST /api/PrintJob/Invoke）
    /// </summary>
    /// <remarks>
    /// 调用方只需要「模板文件编号 + 打印参数」：模板编码是文件编号 <c>SysPrintTemplate.Code</c>；
    /// 参数既可以直接传 JSON 对象（<c>{"orderNo":"SO001"}</c>），也可以传对象字符串（<c>"{\"orderNo\":\"SO001\"}"</c>）——
    /// 外部系统各自的序列化习惯不同，两种形态都接受，落到库里统一存 JSON 对象文本。
    /// </remarks>
    public class PrintInvokeRequest
    {
        /// <summary>模板编码（= 模板文件编号）</summary>
        public string TemplateCode { get; set; } = string.Empty;

        /// <summary>
        /// 打印参数：JSON 对象，或 JSON 对象的字符串（两种写法都支持，见类型说明）
        /// </summary>
        public System.Text.Json.JsonElement? Params { get; set; }

        /// <summary>打印份数（1–99）</summary>
        public int Copies { get; set; } = 1;

        /// <summary>来源标识（外部系统名，便于排查是哪套系统投的）</summary>
        public string? Source { get; set; }

        /// <summary>调用方自己的任务编号（可空；传了按「同租户 + 同编号」幂等返回已有任务）</summary>
        public string? TaskNo { get; set; }
    }

    /// <summary>
    /// 外部打印调用结果
    /// </summary>
    public class PrintInvokeResult
    {
        /// <summary>任务主键</summary>
        public decimal TaskId { get; set; }

        /// <summary>任务编号</summary>
        public string? TaskNo { get; set; }

        /// <summary>模板编码</summary>
        public string? TemplateCode { get; set; }

        /// <summary>模板标题</summary>
        public string? TemplateTitle { get; set; }

        /// <summary>状态（0 待打印；外部重复投递同 TaskNo 时返回已有状态）</summary>
        public int Status { get; set; }

        /// <summary>是否命中幂等（true = 该 TaskNo 已存在，没有新建任务）</summary>
        public bool Duplicated { get; set; }
    }

    /// <summary>
    /// 外部批量打印调用请求（POST /api/PrintJob/InvokeBatch）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 一次提交「多个模板 × 每个模板多组数据」：服务端按「一个数据组 = 一条待打印任务」拆开落库，
    /// 打印服务页面照常轮询认领、逐条预览后由人点打印——浏览器打印必须由人确认，所以不做服务端合并出纸。
    /// </para>
    /// <para>
    /// 只打一个模板的多组数据时，<see cref="Templates"/> 里放一条、数据放进它的 <c>DataSets</c> 即可。
    /// </para>
    /// </remarks>
    public class PrintInvokeBatchRequest
    {
        /// <summary>要打印的模板（可多个；每个模板可带多组数据）</summary>
        public List<PrintInvokeBatchTemplate> Templates { get; set; } = [];

        /// <summary>默认打印份数（1–99；模板项自带份数时以模板项为准）</summary>
        public int Copies { get; set; } = 1;

        /// <summary>来源标识（外部系统名，便于排查是哪套系统投的）</summary>
        public string? Source { get; set; }

        /// <summary>
        /// 批次号（可空）：传了会拼成每条任务的编号 <c>{BatchNo}-0001</c>，
        /// 同一个批次号重发按「同租户 + 同任务编号」幂等返回已有任务，不会重复出纸。
        /// </summary>
        public string? BatchNo { get; set; }
    }

    /// <summary>
    /// 批量打印里的一个模板
    /// </summary>
    public class PrintInvokeBatchTemplate
    {
        /// <summary>模板编码（= 模板文件编号）</summary>
        public string TemplateCode { get; set; } = string.Empty;

        /// <summary>单组打印参数（与 PrintJob/Invoke 的 Params 同口径）；<see cref="DataSets"/> 非空时忽略</summary>
        public System.Text.Json.JsonElement? Params { get; set; }

        /// <summary>多组打印参数：每组生成一条任务，顺序与提交顺序一致</summary>
        public List<System.Text.Json.JsonElement>? DataSets { get; set; }

        /// <summary>这个模板的打印份数（可空 = 用批次上的 Copies）</summary>
        public int? Copies { get; set; }
    }

    /// <summary>
    /// 外部批量打印调用结果
    /// </summary>
    public class PrintInvokeBatchResult
    {
        /// <summary>批次号（请求没传则回空）</summary>
        public string? BatchNo { get; set; }

        /// <summary>本次请求展开后的任务总数</summary>
        public int Total { get; set; }

        /// <summary>新建的任务数</summary>
        public int Created { get; set; }

        /// <summary>命中幂等（该任务编号已存在，没有新建）的条数</summary>
        public int Duplicated { get; set; }

        /// <summary>展开后的每条任务结果（顺序与提交顺序一致）</summary>
        public List<PrintInvokeResult> Tasks { get; set; } = [];
    }

    /// <summary>
    /// 打印渲染载荷（PrintHost 拉模板时用：正文 + 参数定义 + 文件键）
    /// </summary>
    public class PrintTemplatePayload
    {
        /// <summary>模板主键</summary>
        public decimal Id { get; set; }

        /// <summary>模板编码</summary>
        public string? Code { get; set; }

        /// <summary>展示标题</summary>
        public string? Title { get; set; }

        /// <summary>业务分类</summary>
        public string? Category { get; set; }

        /// <summary>版本号</summary>
        public int Version { get; set; }

        /// <summary>模板类型（0 网页打印 / 1 蓝牙打印）</summary>
        public int TemplateType { get; set; }

        /// <summary>参数定义（JSON 数组原文）</summary>
        public string? ParamsDef { get; set; }

        /// <summary>模板正文（.rtpf JSON 原文）</summary>
        public string? Content { get; set; }

        /// <summary>文件管理里的对象键</summary>
        public string? FileKey { get; set; }

        /// <summary>文件字节数</summary>
        public int FileSize { get; set; }
    }

    /// <summary>
    /// 打印模板-按编码取载荷请求
    /// </summary>
    public class PrintTemplateByCodeRequest
    {
        /// <summary>模板编码（= 模板文件编号）</summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>
    /// 打印任务-按主键操作请求（认领 / 取消）
    /// </summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class PrintTaskRequest
    {
        /// <summary>任务主键</summary>
        public decimal Id { get; set; }
    }

    /// <summary>
    /// 打印任务-完成回执请求
    /// </summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class PrintTaskCompleteRequest
    {
        /// <summary>任务主键</summary>
        public decimal Id { get; set; }

        /// <summary>是否成功（false 时 Message 记失败原因）</summary>
        public bool Success { get; set; } = true;

        /// <summary>结果说明</summary>
        public string? Message { get; set; }
    }

    /// <summary>
    /// 打印模板-批量删除请求
    /// </summary>
    /// <remarks>不复用共享的 <c>IdsRequest</c>：这里要允许 Id 以字符串传（雪花 decimal），共享类型不带数字处理策略。</remarks>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class PrintTemplateDeleteRequest
    {
        /// <summary>要删除的模板主键</summary>
        public List<decimal> Ids { get; set; } = [];
    }

    /// <summary>
    /// 条码/二维码渲染请求
    /// </summary>
    public class PrintBarcodeRenderRequest
    {
        /// <summary>
        /// 码制：qr / microqr / datamatrix / aztec / pdf417 / code128 / code39 / ean13 / ean8 / itf
        /// </summary>
        public string? Kind { get; set; } = "qr";

        /// <summary>条码内容（模板里通常来自参数，由打印端替换后再请求渲染）</summary>
        public string? Content { get; set; }

        /// <summary>每个码元的像素数（1–32，默认 4）</summary>
        public int Scale { get; set; } = 4;

        /// <summary>一维码（条形码）的高度像素（1–600，默认 80）</summary>
        public int Height { get; set; } = 80;

        /// <summary>静区宽度（码元数，默认 2）</summary>
        public int Margin { get; set; } = 2;

        /// <summary>前景色（#000000）</summary>
        public string? Foreground { get; set; }

        /// <summary>背景色（#ffffff，透明打印时给空串）</summary>
        public string? Background { get; set; } = "#ffffff";
    }

    /// <summary>
    /// 打印日志-列表输出（在实体基础上补动作文案）
    /// </summary>
    public class SysPrintLogOutDto : SysPrintLog
    {
        /// <summary>动作文案（接口调用 / 认领任务 / 打印 / 预览 / 取消 / 失败）</summary>
        public string ActionText => SysPrintLogAction.Text(Action);

        /// <summary>结果文案（成功 / 失败）</summary>
        public string ResultText => Success ? "成功" : "失败";
    }

    /// <summary>
    /// 打印日志-查询条件
    /// </summary>
    public class SysPrintLogSearchDto : BaseSearch
    {
        /// <summary>模板编码（精确）</summary>
        public string? TemplateCode { get; set; }

        /// <summary>动作（invoke / claim / print / preview / cancel / fail）</summary>
        public string? Action { get; set; }

        /// <summary>关键字：任务号 / 模板编码 / 模板名称 / 操作人</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>
    /// 打印日志-打印服务侧上报请求（浏览器里点「打印」「预览」时回调）
    /// </summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class PrintLogWriteRequest
    {
        /// <summary>模板编码</summary>
        public string? TemplateCode { get; set; }

        /// <summary>任务号（外部调用生成的任务才有）</summary>
        public string? TaskNo { get; set; }

        /// <summary>动作：print / preview / cancel / fail</summary>
        public string? Action { get; set; }

        /// <summary>份数</summary>
        public int Copies { get; set; } = 1;

        /// <summary>打印参数（JSON 对象原文或对象）</summary>
        public JsonElement? Params { get; set; }

        /// <summary>是否成功</summary>
        public bool Success { get; set; } = true;

        /// <summary>结果说明</summary>
        public string? Message { get; set; }

        /// <summary>来源标识（api / web / smoke…；不传由服务端按 web 兜底）</summary>
        public string? Source { get; set; }
    }

    /// <summary>
    /// CPCL 指令测试请求（打印服务生成指令后上传到文件管理，便于人工核对指令是否正确）
    /// </summary>
    /// <remarks>
    /// CPCL 由打印服务的浏览器脚本 <c>cpcl.js</c> 生成（canvas 栅格化只能在浏览器里做），
    /// 这里只负责把生成结果落进文件管理：<c>bizType = print-cpcl</c>、公开可访问的 <c>.txt</c>。
    /// </remarks>
    public class PrintCpclTestRequest
    {
        /// <summary>模板编码（用于文件命名与业务归属）</summary>
        public string? Code { get; set; }

        /// <summary>本次使用的打印参数（原样留档，便于对照指令里的字段值）</summary>
        public JsonElement? Params { get; set; }

        /// <summary>CPCL 指令原文</summary>
        public string? Content { get; set; }

        /// <summary>份数（仅记录，指令里已按份数展开）</summary>
        public int Copies { get; set; } = 1;

        /// <summary>生成时的 DPI（仅记录）</summary>
        public int? Dpi { get; set; }

        /// <summary>降级警告（JSON 数组文本，可空）</summary>
        public string? Warnings { get; set; }
    }

    /// <summary>
    /// CPCL 指令测试结果（文件管理里的那份 .txt）
    /// </summary>
    public class PrintCpclTestResult
    {
        /// <summary>文件主键</summary>
        public decimal FileId { get; set; }

        /// <summary>文件对象键</summary>
        public string? FileKey { get; set; }

        /// <summary>文件名</summary>
        public string? FileName { get; set; }

        /// <summary>访问地址</summary>
        public string? Url { get; set; }

        /// <summary>指令字节数</summary>
        public long Size { get; set; }
    }

    /// <summary>
    /// 打印模板-复制请求
    /// </summary>
    /// <remarks>
    /// 复制只克隆元数据与模板正文，文件管理里会重新上传一份 <c>{新编码}.rtpf</c>；
    /// 两个模板各持自己的文件，删掉其中一个不会影响另一个。
    /// </remarks>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public class PrintTemplateCopyRequest
    {
        /// <summary>源模板主键（与 <see cref="Code"/> 二选一，同时传时优先主键）</summary>
        public decimal Id { get; set; }

        /// <summary>源模板编码（主键为空时按编码取）</summary>
        public string? Code { get; set; }

        /// <summary>新模板编码（留空由服务端生成「源编码 + 4 位随机」，最长 20 字符）</summary>
        public string? NewCode { get; set; }

        /// <summary>新模板名称（留空 = 源名称 + 副本，最长 20 字符）</summary>
        public string? NewName { get; set; }

        /// <summary>
        /// 源模板所属租户（平台管理员在后台复制时必传：只看 Code 可能命中别的租户的同名模板；
        /// 租户身份不用传，服务端按令牌租户处理）
        /// </summary>
        public string? TenantId { get; set; }
    }
}
