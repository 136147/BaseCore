using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using Microsoft.Extensions.Logging;
using SqlSugar;

namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 直接写库的任务执行日志实现（默认实现，也是消息队列不可用时的兜底）
    /// </summary>
    /// <remarks>
    /// 用 <c>ConnInit.GetDbNew()</c> 拿一个独立连接（过滤器/AOP 与请求作用域无关），
    /// 写完立即释放；异常只记日志，不向上抛——调用方是任务回传接口，日志写失败不该让回传失败。
    /// </remarks>
    public class DirectDbJobLogWriter(ILogger<DirectDbJobLogWriter> logger) : IJobLogWriter
    {
        private readonly ILogger<DirectDbJobLogWriter> _logger = logger;

        /// <inheritdoc />
        public async Task WriteAsync(SysJobLog log, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(log);

            try
            {
                using var db = ConnInit.GetDbNew();
                await db.Insertable(log).ExecuteCommandAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[JobLog] 写入任务执行日志失败（jobId={JobId}，code={JobCode}）", log.JobId, log.JobCode);
            }
        }
    }
}
