using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 发件箱派发器：后台扫描 <c>SYS_OUTBOX</c> 里待发送的行，投递到 RabbitMQ，并按指数退避重试。
/// </summary>
/// <remarks>
/// <para>为什么要后台轮询而不是「写库后立刻发」：立刻发要么在事务提交前发（回滚后消息已经在路上），
/// 要么提交后发（进程崩在两者之间就永久丢）。轮询把「一定发出去」交给数据库行，进程随时可以重启。</para>
/// <para>多实例安全：先用 <c>Update ... Where Status = 0</c> 抢占（影响行数为 0 说明别的实例抢到了），
/// 再投递；不会出现两个实例同时发同一条。</para>
/// <para>后台任务没有租户上下文，查询必须显式摘掉软删/租户过滤器（<see cref="DbScope"/>），否则一行都扫不到。</para>
/// </remarks>
public sealed class OutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OutboxDispatcher> _logger;
    private readonly MessagingOptions _options;

    /// <summary>不修改任何 AMQP 属性的空配置（Maomi.MQ 的该参数是非空委托）。</summary>
    private static readonly Action<BasicProperties> NoProperties = _ => { };

    /// <summary>构造。</summary>
    public OutboxDispatcher(IServiceScopeFactory scopeFactory, ILogger<OutboxDispatcher> logger, MessagingOptions options)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = _options.Dispatcher.IntervalSeconds;
        if (!_options.Enabled || interval <= 0)
        {
            _logger.LogInformation("[MQ] 发件箱派发器未启动（Messaging:Enabled={Enabled}，Dispatcher:IntervalSeconds={Interval}）", _options.Enabled, interval);
            return;
        }

        _logger.LogInformation("[MQ] 发件箱派发器已启动：每 {Interval} 秒扫描一次，单批 {Batch} 条", interval, _options.Dispatcher.BatchSize);

        // 启动后稍等，避免和建表/种子抢连接。
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "[MQ] 发件箱派发失败");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 扫描并投递一批待发送消息（公开出来便于运维接口/测试手动触发一次）。
    /// </summary>
    /// <returns>本次成功投递的条数。</returns>
    public async Task<int> DispatchOnceAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        var publisher = scope.ServiceProvider.GetRequiredService<IMessagePublisher>();
        var now = DateTime.Now;

        var rows = await DbScope.IgnoreAllFilters(db.Queryable<SysOutbox>())
            .Where(x => !x.IsDeleted && x.Status == 0 && x.NextRetryTime <= now)
            .OrderBy(x => x.Id)
            .Take(_options.Dispatcher.BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var row in rows)
        {
            // 抢占：把 Status 从 0 改成 1，影响 0 行说明别的实例已经拿走了。
            var claimed = await db.Updateable<SysOutbox>()
                .SetColumns(x => new SysOutbox { Status = 1, UpdatedTime = DateTime.Now })
                .Where(x => x.Id == row.Id && x.Status == 0)
                .ExecuteCommandAsync(cancellationToken);

            if (claimed == 0)
            {
                continue;
            }

            try
            {
                var envelope = new OutboxMessage
                {
                    MessageId = row.MessageId,
                    MessageType = row.MessageType ?? string.Empty,
                    Payload = row.Payload,
                    TenantId = row.TenantId,
                    OccurredAt = row.CreatedTime ?? DateTime.Now,
                    TraceId = row.TraceId
                };

                // 库里存的是「逻辑名」（basecore.log 这种契约名），投递这一刻才翻译成实际队列名：
                // 同一套代码在不同部署上用不同名字空间（见 MqNaming），历史发件箱行因此不用迁移。
                var exchange = MqNaming.Exchange(row.Exchange);
                var routingKey = MqNaming.RoutingKey(string.IsNullOrWhiteSpace(row.RoutingKey) ? row.Queue : row.RoutingKey);
                await publisher.PublishAsync(exchange, routingKey, envelope, NoProperties, cancellationToken);
                sent++;

                await db.Updateable<SysOutbox>()
                    .SetColumns(x => new SysOutbox { Status = 2, PublishedTime = DateTime.Now, LastError = (string?)null })
                    .Where(x => x.Id == row.Id)
                    .ExecuteCommandAsync(cancellationToken);

                _logger.LogDebug("[MQ] 已投递 {Queue}/{MessageId}", row.Queue, row.MessageId);
            }
            catch (Exception ex)
            {
                await MarkFailedAsync(db, row, ex, cancellationToken);
            }
        }

        return sent;
    }

    private async Task MarkFailedAsync(ISqlSugarClient db, SysOutbox row, Exception ex, CancellationToken cancellationToken)
    {
        var retry = row.RetryCount + 1;
        var maxRetry = _options.Dispatcher.MaxRetry;
        var error = $"{ex.GetType().Name}: {ex.Message}";
        if (error.Length > 500)
        {
            error = error[..500];
        }

        try
        {
            if (retry >= maxRetry)
            {
                await db.Updateable<SysOutbox>()
                    .SetColumns(x => new SysOutbox { Status = 3, RetryCount = retry, LastError = error, UpdatedTime = DateTime.Now })
                    .Where(x => x.Id == row.Id)
                    .ExecuteCommandAsync(cancellationToken);

                _logger.LogError(ex, "[MQ] 消息 {MessageId} 重试 {Retry} 次仍失败，已置为失败（状态 3），需人工重投", row.MessageId, retry);
                return;
            }

            // 指数退避：5s、10s、20s… 上限 MaxDelaySeconds。
            var delaySeconds = Math.Min(_options.Dispatcher.BaseDelaySeconds * Math.Pow(2, retry - 1), _options.Dispatcher.MaxDelaySeconds);
            var next = DateTime.Now.AddSeconds(delaySeconds);

            await db.Updateable<SysOutbox>()
                .SetColumns(x => new SysOutbox { Status = 0, RetryCount = retry, NextRetryTime = next, LastError = error, UpdatedTime = DateTime.Now })
                .Where(x => x.Id == row.Id)
                .ExecuteCommandAsync(cancellationToken);

            _logger.LogWarning(ex, "[MQ] 投递 {MessageId} 失败（第 {Retry} 次），{Delay} 秒后重试", row.MessageId, retry, delaySeconds);
        }
        catch (Exception writeEx)
        {
            // 连「记录失败」都写不进去，只能等下一轮扫描（Status 卡在 1 的行需要人工复位）。
            _logger.LogError(writeEx, "[MQ] 记录投递失败状态时又出错（消息 {MessageId}）", row.MessageId);
        }
    }
}
