using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 流水号生成返回Dto
    /// </summary>
    public class NumberSequenceOutDto
    {
        /// <summary>
        /// 流水号规则编号
        /// </summary>
        public string Code { get; set; }
        
        /// <summary>
        /// 流水号个数
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 起始流水号-数字部分，未拼接前缀和日期等
        /// </summary>
        public long StartSeq { get; set; }

        /// <summary>
        /// 起始流水号值
        /// </summary>
        public string StartNumber { get; set; }

        /// <summary>
        /// 结束流水号值
        /// </summary>
        public string EndNumber { get; set; }

        /// <summary>
        /// 流水号列表
        /// <para>一次生成几十万、上千万个时铺开这个数组会撑出上百 MB 响应体（每个号码都是十几字符的字符串），
        /// 所以服务端只在数量不超过阈值时才填充；超过阈值时本数组为空，调用方用
        /// <see cref="StartNumber"/> ~ <see cref="EndNumber"/> + <see cref="Count"/> 自行推算，
        /// 并以 <see cref="NumbersTruncated"/> 判断是否被截断。</para>
        /// </summary>
        public List<string> Numbers { get; set; } = [];

        /// <summary>
        /// 号码明细是否被省略（true 表示 <see cref="Numbers"/> 为空，只有起止号码；号码本身仍然全部占用且连续）
        /// </summary>
        public bool NumbersTruncated { get; set; }

    }

    /// <summary>
    /// 流水号-请求Dto
    /// </summary>
    public class NumberSequenceReqDto
    {
        private string _code = string.Empty;

        /// <summary>
        /// 流水号规则编号
        /// <para>规则保存时统一转大写，生成时如果原样用小写去查，PG 区分大小写会查不到规则并报「规则不存在」。
        /// 在 setter 里统一 Trim + ToUpperInvariant，模型绑定一结束就是规范值，
        /// 这样 [DlsTranLock] 的 key（用的就是 data.Code）也不会因为大小写不同而分成两把锁。</para>
        /// </summary>
        public string Code
        {
            get => _code;
            set => _code = (value ?? string.Empty).Trim().ToUpperInvariant();
        }

        /// <summary>
        /// 流水号申请个数
        /// </summary>
        public int Count { get; set; } = 1;

        /// <summary>
        /// 外部输入参数（字典形式：Key = 前后缀里的非时间占位符名，Value = 替换值），默认空。
        /// <para>例：前缀 <c>DDD{PARTCODE}</c> 时传 <c>new { Params = new { PARTCODE = "TESTPARCODE" } }</c>，
        /// 接口内部会统一转换成 <c>Dictionary&lt;string, string&gt;</c> 再逐项替换；未提供的必填参数会直接报错，不会生成残缺号码。</para>
        /// </summary>
        public object? Params { get; set; }

    }

    /// <summary>
    /// 流水号预览-请求Dto（不落库、不占用 Redis 序号，只按当前时间算一遍给你看）
    /// </summary>
    public class NumberPreviewRequest
    {
        /// <summary>前缀，可含 {yyyyMMdd} 这类 .NET 日期格式占位符</summary>
        public string? Prefix { get; set; }

        /// <summary>后缀，同样支持日期占位符</summary>
        public string? Suffix { get; set; }

        /// <summary>
        /// 日期段格式：号码中间那段日期（如 <c>yyyyMMdd</c>）。
        /// <para>**留空（默认）= 号码里不带日期**，与生成口径一致；调用方要预览带日期的号码就显式传格式。</para>
        /// </summary>
        public string? DateFormat { get; set; }

        /// <summary>流水号位数</summary>
        public int SequenceDigit { get; set; } = 6;

        /// <summary>起始流水数字</summary>
        public int StartSequence { get; set; } = 1;

        /// <summary>
        /// 外部输入参数（字典形式，与生成接口一致），默认空；用于预览时把 <c>{PARTCODE}</c> 这类参数替换成示例值
        /// </summary>
        public object? Params { get; set; }
    }

    /// <summary>
    /// 流水号预览-返回Dto
    /// </summary>
    public class NumberPreviewResult
    {
        /// <summary>展开占位符后的前缀</summary>
        public string Prefix { get; set; } = string.Empty;

        /// <summary>展开占位符后的日期片段</summary>
        public string DatePart { get; set; } = string.Empty;

        /// <summary>展开占位符后的后缀</summary>
        public string Suffix { get; set; } = string.Empty;

        /// <summary>按当前时间算出来的示例流水号</summary>
        public string Sample { get; set; } = string.Empty;

        /// <summary>
        /// 前后缀里需要外部输入值的占位符名称（非时间占位符，如 <c>DDD{PARTCODE}</c> 里的 <c>PARTCODE</c>），
        /// 生成前必须逐项供值；没有参数时为空数组。
        /// </summary>
        public List<string> Parameters { get; set; } = [];

        /// <summary>校验不通过时的错误提示（为空表示可用）</summary>
        public string? Error { get; set; }
    }

}
