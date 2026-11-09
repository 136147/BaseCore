using BaseCore.DBCore.Model;

namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 定时任务执行日志（<c>SYS_JOB_LOG</c>）的写入入口
    /// </summary>
    /// <remarks>
    /// <para>
    /// 调度服务（BaseCore.JobHost）跑完一次任务后，把结果回传给 BaseCore 的
    /// <c>POST /api/UiJobReport/Report</c>，由这里决定明细行怎么落库：
    /// </para>
    /// <list type="bullet">
    /// <item>消息模块关闭（<c>Messaging:Enabled=false</c>）时用 <see cref="DirectDbJobLogWriter"/> 直接 INSERT；</item>
    /// <item>消息模块开启时由 <c>MqJobLogWriter</c> 投进 <c>basecore.job.log</c> 队列，消费者异步落库。</item>
    /// </list>
    /// <para>
    /// 目的与系统日志一致：高频任务（每分钟一次）会在 <c>SYS_JOB_LOG</c> 上产生大量小事务，
    /// 走发件箱后由消费者批量写入，接口响应不再被日志写库拖慢，也让调度侧与日志存储解耦。
    /// </para>
    /// <para>
    /// 实现必须自己吞掉异常（日志落不了库不能影响任务回传本身），并在失败时降级。
    /// </para>
    /// </remarks>
    public interface IJobLogWriter
    {
        /// <summary>
        /// 提交一条任务执行日志（幂等由实现方/消费者负责）
        /// </summary>
        /// <param name="log">已填好 Id / TenantId / CreatedId 等必备字段的日志行</param>
        /// <param name="cancellationToken">取消令牌</param>
        Task WriteAsync(SysJobLog log, CancellationToken cancellationToken = default);
    }
}
