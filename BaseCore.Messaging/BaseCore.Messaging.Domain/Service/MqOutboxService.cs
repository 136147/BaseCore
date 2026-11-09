namespace BaseCore.Messaging.Domain;

/// <summary>
/// 发件箱运维查询：统计、最近消息、手动重投、联调写一条演示消息。
/// </summary>
/// <remarks>
/// 这些方法会跨租户查看消息（运营视角），所以查询用 <see cref="DbScope"/> 显式摘掉租户过滤器；
/// 接入方若要按租户隔离，应在控制器层按当前租户再过滤一次。
/// </remarks>
public interface IMqOutboxService
{
    /// <summary>按状态统计。</summary>
    Task<MqOutboxStatsOutDto> StatsAsync(CancellationToken cancellationToken = default);

    /// <summary>最近消息（按主键倒序，最多 200 条）。</summary>
    Task<List<MqOutboxOutDto>> ListAsync(int take = 50, CancellationToken cancellationToken = default);

    /// <summary>把失败/卡住的行复位为待发送；返回实际复位条数。</summary>
    Task<int> RetryAsync(List<decimal>? ids, CancellationToken cancellationToken = default);

    /// <summary>硬删发件箱行及其收件箱去重行（运维清理）；返回删除的总行数。</summary>
    Task<int> PurgeAsync(List<decimal>? ids, CancellationToken cancellationToken = default);

    /// <summary>往发件箱写一条演示消息（走正常的事务性发件箱路径）。</summary>
    Task<string> EnqueueDemoAsync(MqDemoEnqueueInDto input, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class MqOutboxService : IMqOutboxService
{
    private readonly ISqlSugarClient _db;
    private readonly IOutboxPublisher _outbox;

    /// <summary>构造。</summary>
    public MqOutboxService(ISqlSugarClient db, IOutboxPublisher outbox)
    {
        _db = db;
        _outbox = outbox;
    }

    /// <inheritdoc />
    public async Task<MqOutboxStatsOutDto> StatsAsync(CancellationToken cancellationToken = default)
    {
        // 注意：SqlSugar 的 ISugarQueryable 是可变链式对象，复用同一个 query 连续 .Where 会把条件叠加
        // （Status==0 && Status==1 && …），导致除待发送外的计数恒为 0。这里每个状态单独起一次查询。
        async Task<int> CountOutboxAsync(int status)
        {
            return await DbScope.IgnoreAllFilters(_db.Queryable<SysOutbox>())
                .Where(x => !x.IsDeleted && x.Status == status)
                .CountAsync(cancellationToken);
        }

        return new MqOutboxStatsOutDto
        {
            Pending = await CountOutboxAsync(0),
            Sending = await CountOutboxAsync(1),
            Sent = await CountOutboxAsync(2),
            Failed = await CountOutboxAsync(3),
            InboxCompleted = await DbScope.IgnoreAllFilters(_db.Queryable<SysMqInbox>()).Where(x => x.Status == 1).CountAsync(cancellationToken),
            CheckedAt = DateTime.Now
        };
    }

    /// <inheritdoc />
    public async Task<List<MqOutboxOutDto>> ListAsync(int take = 50, CancellationToken cancellationToken = default)
    {
        var size = Math.Clamp(take, 1, 200);

        // 先在库里取实体行、再在内存里投影：SqlSugar 的 Select 表达式投影对 decimal 主键偶发漏赋值（Id 恒为 0）。
        var rows = await DbScope.IgnoreAllFilters(_db.Queryable<SysOutbox>())
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .Take(size)
            .ToListAsync(cancellationToken);

        return rows.Select(x => new MqOutboxOutDto
        {
            Id = x.Id,
            MessageId = x.MessageId,
            Queue = x.Queue,
            MessageType = x.MessageType,
            Status = x.Status,
            RetryCount = x.RetryCount,
            NextRetryTime = x.NextRetryTime,
            PublishedTime = x.PublishedTime,
            LastError = x.LastError,
            TenantId = x.TenantId,
            CreatedTime = x.CreatedTime
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<int> RetryAsync(List<decimal>? ids, CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        var query = _db.Updateable<SysOutbox>()
            .SetColumns(x => new SysOutbox { Status = 0, NextRetryTime = now, LastError = (string?)null, UpdatedTime = now });

        if (ids is { Count: > 0 })
        {
            // 指定 Id 时允许重投已发送的行（补偿/联调场景：沿用同一个 MessageId 再发一次，
            // 消费端由 SYS_MQ_INBOX 的唯一索引挡掉重复消费）。
            query = query.Where(x => ids.Contains(x.Id) && (x.Status == 3 || x.Status == 1 || x.Status == 2));
        }
        else
        {
            query = query.Where(x => x.Status == 3 || x.Status == 1);
        }

        return await query.ExecuteCommandAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(List<decimal>? ids, CancellationToken cancellationToken = default)
    {
        if (ids is not { Count: > 0 })
        {
            return 0;
        }

        var messageIds = await DbScope.IgnoreAllFilters(_db.Queryable<SysOutbox>())
            .Where(x => ids.Contains(x.Id))
            .Select(x => x.MessageId)
            .ToListAsync(cancellationToken);

        if (messageIds.Count == 0)
        {
            return 0;
        }

        // 收件箱行按 MessageId 关联删除（同一个 MessageId 可能被多个消费者各记一行）。
        // Deleteable 不参与 QueryFilter（那是 Queryable 的软删/租户过滤），这里不需要挂 DbScope。
        var inbox = await _db.Deleteable<SysMqInbox>()
            .Where(x => messageIds.Contains(x.MessageId))
            .ExecuteCommandAsync(cancellationToken);

        var outbox = await _db.Deleteable<SysOutbox>()
            .Where(x => ids.Contains(x.Id))
            .ExecuteCommandAsync(cancellationToken);

        return inbox + outbox;
    }

    /// <inheritdoc />
    public Task<string> EnqueueDemoAsync(MqDemoEnqueueInDto input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _outbox.EnqueueAsync(MqDemoConsumer.QueueName, new DemoEvent
        {
            Text = input.Text,
            Number = input.Number,
            SentAt = DateTime.Now
        }, cancellationToken: cancellationToken);
    }
}
