using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SqlSugar;
using StackExchange.Redis;

namespace BaseCore.Base.Application.Hosting
{
    /// <summary>
    /// 在线会话清理：服务重启后即使没人打开「在线用户」页，也把早已过期的在线行置为下线。
    /// </summary>
    /// <remarks>
    /// 背景：<c>UiSessionWatchdog</c> 只巡查本进程内存里的 SignalR 连接，重启后连接表为空，
    /// 昨天残留的 <c>SYS_ONLINE</c> 行会一直显示「在线」。
    /// 本任务按每一行自己的 <c>UiSessionId</c> 判断（<c>EXISTS UiSession:{sid}</c>，只读不续期），
    /// 不依赖任何进程本地状态，多实例部署同样成立；多实例并发扫描用 Redis 锁互斥。
    /// 老数据没有 <c>UiSessionId</c> 时回落到设备索引三态（null 不判），
    /// 纯接口登录（既无设备、也无界面会话）只在登录缓存也过期后才判死。
    /// </remarks>
    public sealed class UiOnlineSessionCleanup : BackgroundService
    {
        /// <summary>Redis 锁键，保证多实例同一时刻只有一个实例在扫。</summary>
        // 2026-11：带应用前缀（AppKeyScope）。同机多个应用共用一个 Redis 时，
        // 不带前缀的锁会把两个应用的后台清理任务串成互斥（A 应用持锁期间 B 应用整轮跳过）。
        private static string LockKey => AppKeyScope.Scope("UiOnline:CleanupLock");

        /// <summary>登录宽限期：登录端点先写在库行、后写 UiSession，太新的行不参与判定。</summary>
        private static readonly TimeSpan LoginGrace = TimeSpan.FromMinutes(5);

        /// <summary>启动后等一会儿再扫，避免和建表/种子数据抢资源。</summary>
        private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);

        /// <summary>扫描间隔。</summary>
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

        /// <summary>单轮最多处理的在线行数。</summary>
        private const int BatchSize = 200;

        /// <summary>锁的过期时间：一轮扫描远小于它，进程崩了也能自动释放。</summary>
        private static readonly TimeSpan LockExpiry = TimeSpan.FromMinutes(2);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IServiceProvider _root;
        private readonly ILogger<UiOnlineSessionCleanup> _logger;

        public UiOnlineSessionCleanup(
            IServiceScopeFactory scopeFactory,
            IServiceProvider root,
            ILogger<UiOnlineSessionCleanup> logger)
        {
            _scopeFactory = scopeFactory;
            _root = root;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(FirstDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await SweepWithLockAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // 清理是尽力而为的后台任务：单轮失败不影响下一轮。
                    _logger.LogWarning(ex, "在线会话清理失败，下一轮重试");
                }

                try
                {
                    await Task.Delay(Interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        /// <summary>多实例互斥：拿不到锁说明别的实例正在扫，本轮直接跳过。</summary>
        private async Task SweepWithLockAsync(CancellationToken cancellationToken)
        {
            // 管理界面可能在宿主里根本没挂（纯 API 部署），那就没有界面会话可判，直接退出。
            if (_root.GetService<IUiOnlineSessionProbe>() is null)
            {
                return;
            }

            IDatabase? redis = null;
            var lockValue = Guid.NewGuid().ToString("N");
            try
            {
                var multiplexer = _root.GetService<IConnectionMultiplexer>();
                if (multiplexer is not null && multiplexer.IsConnected)
                {
                    redis = multiplexer.GetDatabase(AppSettingsConfigHelper.DlsDb);
                    if (!await redis.LockTakeAsync(LockKey, lockValue, LockExpiry))
                    {
                        return;
                    }
                }

                await SweepAsync(cancellationToken);
            }
            finally
            {
                if (redis is not null)
                {
                    try
                    {
                        await redis.LockReleaseAsync(LockKey, lockValue);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "释放在线会话清理锁失败（锁会自然过期）");
                    }
                }
            }
        }

        private async Task SweepAsync(CancellationToken cancellationToken)
        {
            var probe = _root.GetService<IUiOnlineSessionProbe>();
            if (probe is null)
            {
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
            var loginCache = scope.ServiceProvider.GetService<LoginCacheService>();
            var cutoff = DateTime.Now - LoginGrace;

            // ① 有界面会话 / 有设备指纹的行：按行自己的 sid 判，老数据回落设备索引。
            var rows = await db.Queryable<SysOnline>()
                .ForPlatform()
                .Where(x => !x.IsDeleted
                    && x.OnlineStatus == OnlineStatusEnum.Online
                    && x.LoginTime <= cutoff
                    && ((x.UiSessionId != null && x.UiSessionId != "")
                        || (x.DeviceId != null && x.DeviceId != "")))
                .OrderBy(x => x.LoginTime, OrderByType.Asc)
                .Take(BatchSize)
                .ToListAsync();

            var deadIds = new List<decimal>();
            foreach (var row in rows)
            {
                var alive = await IsRowAliveAsync(probe, row);
                if (alive == false)
                {
                    deadIds.Add(row.Id);
                }
            }

            // ② 纯接口登录（无设备、无界面会话）：只有登录缓存也没了才算死。
            var apiRows = await db.Queryable<SysOnline>()
                .ForPlatform()
                .Where(x => !x.IsDeleted
                    && x.OnlineStatus == OnlineStatusEnum.Online
                    && x.LoginTime <= cutoff
                    && (x.UiSessionId == null || x.UiSessionId == "")
                    && (x.DeviceId == null || x.DeviceId == ""))
                .OrderBy(x => x.LoginTime, OrderByType.Asc)
                .Take(BatchSize)
                .ToListAsync();

            foreach (var row in apiRows)
            {
                if (row.UserId is null or <= 0)
                {
                    continue;
                }

                var expireAt = loginCache?.GetSessionExpireAt(row.TenantId ?? "", row.UserId.Value, row.DeviceType, row.SessionId);
                if (expireAt is null)
                {
                    deadIds.Add(row.Id);
                }
            }

            if (deadIds.Count == 0)
            {
                return;
            }

            var now = db.GetDate();
            var affected = await db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
                    LogoutTime = now
                })
                .Where(x => deadIds.Contains(x.Id) && x.OnlineStatus == OnlineStatusEnum.Online)
                .ExecuteCommandAsync();

            _logger.LogInformation(
                "在线会话清理：本批扫描 {Scanned} 行（界面 {UiRows} / 接口 {ApiRows}），判定过期 {Dead} 行，实际更新 {Affected} 行",
                rows.Count + apiRows.Count,
                rows.Count,
                apiRows.Count,
                deadIds.Count,
                affected);
        }

        /// <summary>一行是否还活着：优先看这一行自己的界面会话，老数据回落到设备索引（三态）。</summary>
        private static async Task<bool?> IsRowAliveAsync(IUiOnlineSessionProbe probe, SysOnline row)
        {
            if (!string.IsNullOrWhiteSpace(row.UiSessionId))
            {
                return await probe.IsSessionActiveAsync(row.UiSessionId);
            }

            return await probe.IsDeviceActiveAsync(row.DeviceId);
        }
    }
}
