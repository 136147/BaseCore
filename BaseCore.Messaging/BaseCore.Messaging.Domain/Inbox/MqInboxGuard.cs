namespace BaseCore.Messaging.Domain;

/// <summary>
/// 消费端幂等屏障：以「租户 + 消费者 + 消息 ID」为唯一键，在 <c>SYS_MQ_INBOX</c> 里登记处理状态。
/// </summary>
/// <remarks>
/// <para>RabbitMQ 的投递语义是「至少一次」：网络抖动、消费者未 ack 就重启，同一条消息会被再投一次。
/// 只靠 MQ 无法做到恰好一次，必须由消费端自己挡重复——这就是 inbox 的作用。</para>
/// <para>用法：<c>TryBeginAsync</c> 返回 true 才执行业务；业务成功 <c>CompleteAsync</c>，失败 <c>FailAsync</c>。
/// 返回 false 表示这条消息以前已经处理过（或正在被另一个实例处理），直接确认即可。</para>
/// <para><b>租户用空串而不是 NULL</b>：PostgreSQL 的唯一索引把 NULL 视为互不相等，
/// 若 TenantId 为 NULL，重复消息能插入第二行，幂等就失效了。</para>
/// </remarks>
public sealed class MqInboxGuard
{
    private readonly ISqlSugarClient _db;
    private readonly ILogger<MqInboxGuard> _logger;

    /// <summary>构造。</summary>
    public MqInboxGuard(ISqlSugarClient db, ILogger<MqInboxGuard> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// 尝试登记「这条消息开始处理」。返回 true 表示可以执行；false 表示重复消息，应直接确认。
    /// </summary>
    public async Task<bool> TryBeginAsync(string consumer, string messageId, string? tenantId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(consumer) || string.IsNullOrWhiteSpace(messageId))
        {
            // 没有幂等键就不做去重（消息本身异常，交给业务/死信处理）。
            return true;
        }

        var tenant = tenantId ?? string.Empty;

        var exists = await DbScope.IgnoreAllFilters(_db.Queryable<SysMqInbox>())
            .Where(x => x.TenantId == tenant && x.Consumer == consumer && x.MessageId == messageId)
            .AnyAsync(cancellationToken);

        if (exists)
        {
            _logger.LogInformation("[MQ] 重复消息已忽略：consumer={Consumer} messageId={MessageId}", consumer, messageId);
            return false;
        }

        var row = new SysMqInbox
        {
            // 主键没有自增，必须自己取雪花 ID（漏写会以 0 入库，第二条就撞 pkey）。
            Id = YitIdHelper.NextId(),
            TenantId = tenant,
            MessageId = messageId,
            Consumer = consumer,
            Status = 0,
            RetryCount = 0,
            ReceivedTime = DateTime.Now,
            CreatedTime = DateTime.Now
        };

        try
        {
            await _db.Insertable(row).ExecuteCommandAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (IsDuplicateKey(ex))
        {
            // 并发下两个实例同时通过上面的 exists 检查，唯一索引会挡住第二个。
            _logger.LogInformation("[MQ] 并发重复消息已忽略：consumer={Consumer} messageId={MessageId}", consumer, messageId);
            return false;
        }
    }

    /// <summary>标记处理成功。</summary>
    public Task CompleteAsync(string consumer, string messageId, string? tenantId, CancellationToken cancellationToken = default)
        => UpdateAsync(consumer, messageId, tenantId, 1, null, cancellationToken);

    /// <summary>
    /// 检查「这条消息以前是否已经处理成功」。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="TryBeginAsync"/> 的区别：它不在处理前抢占登记、只在处理成功后落标记（<see cref="MarkCompletedAsync"/>），
    /// 所以处理失败时消息重投不会被误判成「重复消息」而被静默丢弃。
    /// 适合「重放一次比漏放一次代价更大」的消费（如死信告警邮件）。
    /// </remarks>
    public async Task<bool> IsCompletedAsync(string consumer, string messageId, string? tenantId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(consumer) || string.IsNullOrWhiteSpace(messageId))
        {
            return false;
        }

        var tenant = tenantId ?? string.Empty;

        return await DbScope.IgnoreAllFilters(_db.Queryable<SysMqInbox>())
            .Where(x => x.TenantId == tenant && x.Consumer == consumer && x.MessageId == messageId && x.Status == 1)
            .AnyAsync(cancellationToken);
    }

    /// <summary>
    /// 登记「这条消息已处理完成」。已存在同名行（并发或重投）时把它置为成功，不报错。
    /// </summary>
    public async Task MarkCompletedAsync(string consumer, string messageId, string? tenantId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(consumer) || string.IsNullOrWhiteSpace(messageId))
        {
            return;
        }

        var tenant = tenantId ?? string.Empty;

        var row = new SysMqInbox
        {
            // 主键没有自增，必须自己取雪花 ID。
            Id = YitIdHelper.NextId(),
            TenantId = tenant,
            MessageId = messageId,
            Consumer = consumer,
            Status = 1,
            RetryCount = 0,
            ReceivedTime = DateTime.Now,
            CompletedTime = DateTime.Now,
            CreatedTime = DateTime.Now
        };

        try
        {
            await _db.Insertable(row).ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex) when (IsDuplicateKey(ex))
        {
            await CompleteAsync(consumer, messageId, tenant, cancellationToken);
        }
        catch (Exception ex)
        {
            // 屏障写失败不影响业务结果（邮件已经发出去了），但要让运维看到。
            _logger.LogError(ex, "[MQ] 登记幂等完成标记失败：consumer={Consumer} messageId={MessageId}", consumer, messageId);
        }
    }

    /// <summary>标记处理失败；<paramref name="final"/> 为 true 表示重试耗尽（状态 2），否则保留为处理中等待重投。</summary>
    public Task FailAsync(string consumer, string messageId, string? tenantId, string? error, bool final = false, CancellationToken cancellationToken = default)
        => UpdateAsync(consumer, messageId, tenantId, final ? 2 : 0, error, cancellationToken);

    private async Task UpdateAsync(string consumer, string messageId, string? tenantId, int status, string? error, CancellationToken cancellationToken)
    {
        var tenant = tenantId ?? string.Empty;
        if (error is { Length: > 500 })
        {
            error = error[..500];
        }

        try
        {
            await _db.Updateable<SysMqInbox>()
                .SetColumns(x => new SysMqInbox
                {
                    Status = status,
                    CompletedTime = status == 1 ? DateTime.Now : null,
                    LastError = error,
                    RetryCount = x.RetryCount + 1,
                    UpdatedTime = DateTime.Now
                })
                .Where(x => x.TenantId == tenant && x.Consumer == consumer && x.MessageId == messageId)
                .ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // 屏障写失败不影响业务结果，但要让运维看到。
            _logger.LogError(ex, "[MQ] 更新幂等屏障失败：consumer={Consumer} messageId={MessageId}", consumer, messageId);
        }
    }

    private static bool IsDuplicateKey(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("23505", StringComparison.Ordinal)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                || message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UNIQUE constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
