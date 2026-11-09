using System;
using System.Threading;
using System.Threading.Tasks;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using SqlSugar;

namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 直写数据库的日志写入器（默认实现）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与改造前的行为完全一致：拿到当前作用域的 SqlSugar 客户端副本，直接 INSERT 一行。
    /// 它同时是消息队列写法的兜底——<c>MqLogWriter</c> 投递发件箱失败时会转调本类，
    /// 保证「日志不会因为 MQ 挂了而丢」。
    /// </para>
    /// <para>
    /// 每次写入独立取一个 <c>CopyNew()</c> 客户端并 <c>using</c> 释放：日志写入发生在过滤器里，
    /// 可能跨过业务事务的边界，复用一个长连接client更容易撞上并发/事务串味。
    /// </para>
    /// </remarks>
    public class DirectDbLogWriter : ISystemLogWriter
    {
        /// <inheritdoc />
        public async Task WriteOperationLogAsync(SysOperationLog log, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(log);

            using var db = ConnInit.GetDbNew();
            await db.Insertable(log).ExecuteCommandAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task WriteAccessLogAsync(ApiAccessLog log, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(log);

            using var db = ConnInit.GetDbNew();
            await db.Insertable(log).ExecuteCommandAsync(cancellationToken);
        }
    }
}
