namespace LogHelper
{
    /// <summary>
    /// 结构化日志的级别（与 <c>Microsoft.Extensions.Logging.LogLevel</c> 一一对应）
    /// </summary>
    public enum LogSinkLevel
    {
        /// <summary>Trace</summary>
        Trace = 0,

        /// <summary>Debug</summary>
        Debug = 1,

        /// <summary>Information</summary>
        Information = 2,

        /// <summary>Warning</summary>
        Warning = 3,

        /// <summary>Error</summary>
        Error = 4,

        /// <summary>Critical</summary>
        Critical = 5
    }

    /// <summary>
    /// 日志落点（结构化日志「接管」<c>LogSaveHelper</c> 的唯一入口）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 历史实现是「<c>LogSaveHelper</c> 自己开队列写 <c>Data/{类型}/{类型}-yyyyMMdd.txt</c>」：
    /// 静态类、无级别、无结构化字段、异常全靠吞噬，排查只能 grep 文本。引入 Serilog 后由
    /// <c>AddBaseCoreLogging()</c> 注册一个处理器：<b>有处理器就下发到结构化日志，没有处理器才落文件</b>。
    /// </para>
    /// <para>
    /// 这样只引用 <c>BaseCore.Dependencies</c>（不启 Serilog）的消费方行为完全不变；
    /// 而底座宿主（或任何调了 <c>AddBaseCoreLogging()</c> 的服务）拿到的是带级别、带异常堆栈（<c>Exception</c>）、
    /// 带分类的结构化事件，可以直接上采集器。
    /// </para>
    /// <para>
    /// 处理器签名：<c>(分类, 级别, 消息, 异常) =&gt; 是否已处理</c>。返回 <c>false</c> 表示这次不接管，
    /// 调用方会退回文件队列（例如 Serilog 自身写失败）。
    /// </para>
    /// </remarks>
    public static class LogSink
    {
        /// <summary>
        /// 结构化日志处理器；为空表示没有接结构化日志（退回文件队列）
        /// </summary>
        public static Func<string, LogSinkLevel, string, Exception?, bool>? Handler { get; set; }

        /// <summary>
        /// 是否已接入结构化日志
        /// </summary>
        public static bool IsAttached => Handler is not null;

        /// <summary>
        /// 尝试交给结构化日志；返回 <c>true</c> 表示已被接管（调用方不要再写文件）
        /// </summary>
        public static bool TryWrite(string category, LogSinkLevel level, string message, Exception? exception = null)
        {
            var handler = Handler;
            if (handler is null)
            {
                return false;
            }

            try
            {
                return handler(category, level, message, exception);
            }
            catch
            {
                // 结构化日志自身出问题不能影响业务：交回文件队列兜底
                return false;
            }
        }
    }
}
