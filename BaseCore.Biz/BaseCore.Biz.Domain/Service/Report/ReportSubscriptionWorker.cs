using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表订阅后台调度：按固定间隔扫描到期订阅并执行（不依赖 JobHost，单机部署也能跑）
/// </summary>
/// <remarks>
/// 间隔取 <c>Report:Subscription:PollSeconds</c>（默认 60 秒，最小 10 秒）；启动后先等 15 秒，
/// 避开宿主启动期的建表/种子阶段。每轮最多执行 20 条，失败的订阅也会推进 <c>NextRunTime</c>，
/// 不会因为一条报错把整轮卡死。
/// </remarks>
public sealed class ReportSubscriptionWorker(IServiceScopeFactory scopeFactory, ILogger<ReportSubscriptionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollSeconds = Math.Max(10, App.GetConfig<int?>("Report:Subscription:PollSeconds") ?? 60);
        logger.LogInformation("[报表订阅] 调度已启动，轮询间隔 {Seconds} 秒", pollSeconds);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<ISysReportSubscriptionService>();
                var executed = await service.RunDueAsync(stoppingToken);
                if (executed > 0)
                {
                    logger.LogInformation("[报表订阅] 本轮执行 {Count} 条到期订阅", executed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "[报表订阅] 调度轮询失败");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
