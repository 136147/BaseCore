using Microsoft.Extensions.Hosting;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 把 Redis 频道上的跨实例 Socket 指令接回本进程：收到别的实例发来的踢人/广播指令后，
/// 交给 <see cref="InternalSocketNotifier.DeliverLocalAsync"/> 只处理<b>本进程里</b>的连接。
/// </summary>
/// <remarks>
/// 用 <see cref="BackgroundService"/> 而不是在 <c>AddBaseCoreAdmin</c> 里同步订阅：
/// ①订阅是异步的，必须等宿主起来；②订阅断了（Redis 重启/网络抖动）要能重试，
/// 放在循环里比在启动路径里做一次稳；③宿主按 <c>Program.cs</c> 的注释显式 AddHostedService
/// （Furion 的 builder.Inject 路径不会自动登记 IHostedService）。
/// </remarks>
public sealed class InternalSocketBackplaneRelay(
    InternalSocketBackplane Backplane,
    InternalSocketNotifier Notifier,
    ILogger<InternalSocketBackplaneRelay> Logger) : BackgroundService
{
    /// <summary>订阅失败后的重试间隔</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Backplane.Enabled)
        {
            Logger.LogInformation("内部 Socket：未检测到 Redis 连接，跨实例广播不可用（单实例部署无影响）");
            return;
        }

        Logger.LogInformation(
            "内部 Socket：本实例 {InstanceId} 开始监听跨实例频道 {Channel}",
            Backplane.InstanceId,
            InternalSocketBackplane.ChannelName);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Backplane.SubscribeAsync(Notifier.DeliverLocalAsync, stoppingToken);
                // SubscribeAsync 只负责挂上回调，挂完就返回；挂住不退出，等停机
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "内部 Socket：订阅跨实例频道失败，{Seconds} 秒后重试", RetryDelay.TotalSeconds);
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
