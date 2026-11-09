using BaseCore.DBCore.Model;

namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 系统日志（操作日志 / 接口访问日志）的写入通道。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么要抽一层：日志是「高频、只追加、可短暂延迟」的数据，和业务写入的可靠性要求不同。
    /// 直接 INSERT 有两个问题：① 每次写接口都同步打一次库，日志量大时把连接池和 WAL 吃掉；
    /// ② 日志表随业务量线性增长，单表过大后按时间范围查询会退化。
    /// </para>
    /// <para>
    /// 本接口有两个实现：
    /// </para>
    /// <list type="bullet">
    /// <item><see cref="DirectDbLogWriter"/>：默认实现，直接 INSERT（消息模块未启用、或投递失败时的兜底）；</item>
    /// <item><c>MqLogWriter</c>（BaseCore.Messaging）：把日志投进发件箱，由 <c>basecore.log</c> 队列异步落库，
    /// 重试仍失败的消息进死信队列 <c>basecore.log.dlq</c>。</item>
    /// </list>
    /// <para>
    /// 过滤器只依赖本接口，因此「日志走不走 MQ」完全是装配期的事：<c>Messaging:Enabled=false</c> 时自动退回直写，
    /// 业务代码无需感知。实现必须自己吞掉异常（日志失败绝不影响业务接口）。
    /// </para>
    /// </remarks>
    public interface ISystemLogWriter
    {
        /// <summary>写入一条操作日志。</summary>
        Task WriteOperationLogAsync(SysOperationLog log, CancellationToken cancellationToken = default);

        /// <summary>写入一条接口访问日志。</summary>
        Task WriteAccessLogAsync(ApiAccessLog log, CancellationToken cancellationToken = default);
    }
}
