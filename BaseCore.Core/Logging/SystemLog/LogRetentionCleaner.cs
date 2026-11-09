using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseCore.DBCore.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SqlSugar;

namespace BaseCore.Core.Logging.SystemLog
{
    /// <summary>
    /// 日志保留期清理器：按租户把超过保留天数的操作日志 / 接口访问日志<b>物理删除</b>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 保留天数取自 <c>SYS_CONFIG</c> 的 <c>sys.logRetention</c>（<c>RuntimeSettingHelper.ResolveLogRetentionDays</c>）：
    /// 本租户行 → 平台行（PLATFORM）→ 默认 180 天。所以「系统配置」与「平台配置」两处改的是同一套生效链路，
    /// 平台那行是全局默认值，租户那行是覆盖值。
    /// </para>
    /// <para>
    /// 为什么分批：一条 <c>DELETE ... WHERE createdtime &lt; ?</c> 命中几十万行时会长时间持锁、撑大 WAL，
    /// 期间后台派发/业务写入都可能被拖慢。这里「先按主键取一批 → 按主键删」循环，
    /// 每批 <see cref="LogRetentionOptions.BatchSize"/> 行，单轮每租户最多
    /// <see cref="LogRetentionOptions.MaxBatchesPerRun"/> 批，剩下的等下一轮，不追求一次清空。
    /// </para>
    /// <para>
    /// 后台任务没有 HttpContext：必须用 <see cref="DbScope.IgnoreAllFilters{T}"/> 摘掉租户与软删过滤器，
    /// 否则只能扫到「当前租户 + 未软删」的行，清理等于没做。
    /// </para>
    /// </remarks>
    public sealed class LogRetentionCleaner : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<LogRetentionCleaner> _logger;
        private readonly LogRetentionOptions _options;

        /// <summary>构造。</summary>
        public LogRetentionCleaner(
            IServiceScopeFactory scopeFactory,
            ILogger<LogRetentionCleaner> logger,
            IOptions<LogRetentionOptions> options)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value;
        }

        /// <inheritdoc />
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled || _options.IntervalHours <= 0)
            {
                _logger.LogInformation("[LogRetention] 日志清理未启用（Enabled={Enabled}，IntervalHours={Interval}）", _options.Enabled, _options.IntervalHours);
                return;
            }

            _logger.LogInformation("[LogRetention] 日志清理已启动：每 {Interval} 小时一次，单批 {Batch} 行，单轮每租户最多 {Batches} 批",
                _options.IntervalHours, _options.BatchSize, _options.MaxBatchesPerRun);

            if (!await DelayAsync(TimeSpan.FromSeconds(Math.Max(0, _options.StartupDelaySeconds)), stoppingToken))
            {
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await CleanupOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "[LogRetention] 本轮日志清理失败（不影响业务，下一轮继续）");
                }

                if (!await DelayAsync(TimeSpan.FromHours(_options.IntervalHours), stoppingToken))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// 执行一轮清理（公开出来便于运维/自检手动触发一次）。
        /// </summary>
        /// <returns>本轮物理删除的行数。</returns>
        public async Task<int> CleanupOnceAsync(CancellationToken cancellationToken = default)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();

            var tenants = LoadTenantScopes(db);
            var batchSize = Math.Clamp(_options.BatchSize, 100, 20000);
            var maxBatches = Math.Clamp(_options.MaxBatchesPerRun, 1, 2000);
            var deleted = 0;

            foreach (var (tenant, label) in tenants)
            {
                var days = RuntimeSettingHelper.ResolveLogRetentionDays(db, tenant);
                var cutoff = DateTime.Now.AddDays(-days);

                var opDeleted = await DeleteInBatchesAsync(
                    batchSize,
                    maxBatches,
                    ids => db.Deleteable<SysOperationLog>().Where(x => ids.Contains(x.Id)).ExecuteCommandAsync(cancellationToken),
                    (take) => db.Queryable<SysOperationLog>()
                        .IgnoreAllFilters()
                        .Where(x => x.TenantId == tenant && x.CreatedTime < cutoff)
                        .OrderBy(x => x.Id)
                        .Take(take)
                        .Select(x => x.Id)
                        .ToListAsync(cancellationToken));

                var accessDeleted = await DeleteInBatchesAsync(
                    batchSize,
                    maxBatches,
                    ids => db.Deleteable<ApiAccessLog>().Where(x => ids.Contains(x.Id)).ExecuteCommandAsync(cancellationToken),
                    (take) => db.Queryable<ApiAccessLog>()
                        .IgnoreAllFilters()
                        .Where(x => x.TenantId == tenant && x.CreatedTime < cutoff)
                        .OrderBy(x => x.Id)
                        .Take(take)
                        .Select(x => x.Id)
                        .ToListAsync(cancellationToken));

                deleted += opDeleted + accessDeleted;

                if (opDeleted + accessDeleted > 0)
                {
                    _logger.LogInformation(
                        "[LogRetention] 已清理 {Label}（保留 {Days} 天，截止 {Cutoff:yyyy-MM-dd HH:mm}）：操作日志 {Op} 条、接口日志 {Access} 条",
                        label, days, cutoff, opDeleted, accessDeleted);
                }
            }

            return deleted;
        }

        /// <summary>
        /// 需要清理的租户范围：所有未删除租户 + 平台（PLATFORM）+ 归属为空的历史行。
        /// </summary>
        /// <remarks>
        /// <c>TenantId</c> 为空的日志只可能来自「没带租户上下文的内部调用」，按平台保留天数清理，避免永远清不掉。
        /// </remarks>
        private static List<(string? Tenant, string Label)> LoadTenantScopes(ISqlSugarClient db)
        {
            var codes = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var result = codes
                .Select(code => ((string?)code, code))
                .ToList();

            if (!result.Any(x => string.Equals(x.Item1, RuntimeSettingHelper.PlatformScope, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add((RuntimeSettingHelper.PlatformScope, RuntimeSettingHelper.PlatformScope));
            }

            // 历史无租户行（TenantId 为空/空串）按平台保留期一并清理
            result.Add((null, "（无租户归属）"));

            return result;
        }

        private async Task<int> DeleteInBatchesAsync(
            int batchSize,
            int maxBatches,
            Func<List<decimal>, Task<int>> delete,
            Func<int, Task<List<decimal>>> loadIds)
        {
            var total = 0;
            for (var i = 0; i < maxBatches; i++)
            {
                var ids = await loadIds(batchSize);
                if (ids.Count == 0)
                {
                    break;
                }

                total += await delete(ids);

                if (ids.Count < batchSize)
                {
                    break;
                }
            }

            return total;
        }

        private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stoppingToken)
        {
            if (delay <= TimeSpan.Zero)
            {
                return !stoppingToken.IsCancellationRequested;
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
