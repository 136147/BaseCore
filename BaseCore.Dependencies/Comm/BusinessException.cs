using System;

namespace BaseCore
{
    /// <summary>
    /// 业务异常：表示「请求本身合法、但业务规则不允许」的情况（编码重复、状态不允许、余额不足……）。
    /// <para>
    /// 统一结果提供者（<c>CustomUnifyResultProvider.OnException</c>）识别到该类型时：
    /// 返回 <b>HTTP 200</b> + <c>{ code: 200, succeeded: false, message, bizCode }</c>，
    /// 前端可以按 <see cref="BizCode"/> 精准分支，而不必解析中文提示。
    /// </para>
    /// <para>
    /// 与 Furion 的 <c>Oops.Oh</c> 的区别：<c>Oops</c> 用于「提示语」场景（状态码由框架决定），
    /// <see cref="BusinessException"/> 用于「需要机器识别的业务失败」。系统异常（空引用、超时等）
    /// 不要包装成它，否则会被当成 200 成功性响应、掩盖故障。
    /// </para>
    /// </summary>
    public class BusinessException : Exception
    {
        /// <summary>
        /// 机器可读的业务码，建议「大写下划线」格式，如 <c>MATERIAL_CODE_DUPLICATE</c>、
        /// <c>AUTH_INVALID_CREDENTIALS</c>；可为空（此时前端只能看 message）。
        /// </summary>
        public string? BizCode { get; }

        /// <summary>
        /// 附加数据（可选）：如冲突字段名、当前状态值等，前端可据此高亮具体输入项。
        /// </summary>
        public object? Payload { get; }

        public BusinessException(string? bizCode, string message, object? payload = null, Exception? innerException = null)
            : base(message, innerException)
        {
            BizCode = bizCode;
            Payload = payload;
        }

        /// <summary>
        /// 只给提示、不带业务码的便捷构造。
        /// </summary>
        public BusinessException(string message) : this(null, message)
        {
        }
    }
}
