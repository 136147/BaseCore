namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 日志保留期清理的装配选项（配置节 <c>BaseCore:Logging:Retention</c>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 「日志保留多少天」是<b>业务配置</b>，落在 <c>SYS_CONFIG</c>（编码 <c>sys.logRetention</c>，默认 180 天），
    /// 系统配置页 / 平台配置页都能改，改完 30 秒内生效（<c>RuntimeSettingHelper</c> 的缓存 TTL）。
    /// 本类只控制<b>清理任务本身</b>的频率与批量，跟保留天数无关。
    /// </para>
    /// <para>
    /// 清理是「物理删除」而不是软删除：日志表体积才是性能问题的根因，留一堆 <c>IsDeleted=true</c> 的行没有意义。
    /// </para>
    /// </remarks>
    public sealed class LogRetentionOptions
    {
        /// <summary>配置节名称。</summary>
        public const string SectionName = "BaseCore:Logging:Retention";

        /// <summary>是否启用日志清理（默认启用）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>清理间隔（小时），默认 24；小于等于 0 视为不启用。</summary>
        public int IntervalHours { get; set; } = 24;

        /// <summary>宿主启动后等多久再跑第一次（秒），默认 120：避开建表/种子与启动高峰。</summary>
        public int StartupDelaySeconds { get; set; } = 120;

        /// <summary>单批删除行数，默认 2000：一次 DELETE 太大会长时间持锁（PostgreSQL 还会涨 WAL）。</summary>
        public int BatchSize { get; set; } = 2000;

        /// <summary>单轮每个租户最多删几批，默认 50（= 10 万行/轮/租户），剩下的等下一轮继续。</summary>
        public int MaxBatchesPerRun { get; set; } = 50;
    }
}
