using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore
{
    /// <summary>
    /// 返回结果类
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class ApiRepData<T> 
    {
        /// <summary>
        /// 返回状态码
        /// </summary>
        public int Code { get; set; }

        /// <summary>
        /// 是否成功
        /// </summary>
        public bool Succeeded { get; set; }

        /// <summary>
        /// 错误异常信息
        /// </summary>
        public object? Message { get; set; }

        /// <summary>
        /// 附加数据
        /// </summary>
        public object? Extras { get; set; }

        /// <summary>
        /// 数据
        /// </summary>
        public T? Data { get; set; }

        /// <summary>
        /// 时间戳
        /// </summary>
        public long Timestamp { get; set; }

        /// <summary>
        /// 机器可读的业务码（仅业务异常时返回，如 <c>MATERIAL_CODE_DUPLICATE</c>）。
        /// 为空时不出现在 JSON 里，保持老响应的字节不变。
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BizCode { get; set; }

        /// <summary>
        /// 链路追踪 ID（当前 <see cref="System.Diagnostics.Activity"/> 的 Id）；
        /// 报错时把它贴给运维就能直接定位到那次请求。为空时不出现在 JSON 里。
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TraceId { get; set; }

        /// <summary>
        /// 正常结果
        /// </summary>
        /// <param name="data"></param>
        /// <param name="message"></param>
        /// <returns></returns>
        public static ApiRepData<T> Success(T data, string message = "success")
        {
            return new ApiRepData<T>
            {
                Code = 200,
                Message = message,
                Data = data,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
        }

        /// <summary>
        /// 错误结果
        /// </summary>
        /// <param name="message"></param>
        /// <param name="code"></param>
        /// <returns></returns>
        public static ApiRepData<T> Error(string message, int code = 500)
        {
            return new ApiRepData<T>
            {
                Code = code,
                Message = message,
                Data = default,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
        }
    }
}
