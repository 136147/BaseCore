namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 框架统一返回体（与 <c>CustomUnifyResultProvider</c> 的 ApiRepData 结构对齐）
    /// </summary>
    public class UiApiResult
    {
        /// <summary>HTTP 状态码</summary>
        public int Code { get; set; }

        /// <summary>是否成功</summary>
        public bool Succeeded { get; set; }

        /// <summary>错误信息（成功时为空）</summary>
        public string? Message { get; set; }

        /// <summary>服务器时间戳（Unix 毫秒）</summary>
        public long Timestamp { get; set; }

        /// <summary>附加数据（框架可能返回，界面不依赖）</summary>
        public JsonElement? Extras { get; set; }

        /// <summary>
        /// 本次调用在服务端「操作日志」里的记录ID（响应头 X-Op-Log-Id 带回，失败时才有意义）。
        /// 用户拿着它到「操作日志」按「消息ID」一查，就能看到这次调用的详情与错误原因。
        /// </summary>
        public string? LogId { get; set; }
    }

    /// <summary>
    /// 带业务数据的框架统一返回体
    /// </summary>
    /// <typeparam name="T">业务数据类型</typeparam>
    public class UiApiResult<T> : UiApiResult
    {
        /// <summary>业务数据</summary>
        public T? Data { get; set; }
    }
}
