namespace BaseCore.Messaging.Domain;

/// <summary>发件箱统计（按状态计数）。</summary>
public sealed class MqOutboxStatsOutDto
{
    /// <summary>待发送（状态 0）。</summary>
    public int Pending { get; set; }

    /// <summary>发送中（状态 1，进程崩溃可能残留，需要人工复位）。</summary>
    public int Sending { get; set; }

    /// <summary>已发送（状态 2）。</summary>
    public int Sent { get; set; }

    /// <summary>发送失败（状态 3，超过最大重试）。</summary>
    public int Failed { get; set; }

    /// <summary>消费侧已成功处理的消息数（SYS_MQ_INBOX.Status = 1）。</summary>
    public int InboxCompleted { get; set; }

    /// <summary>统计时间。</summary>
    public DateTime CheckedAt { get; set; }
}

/// <summary>发件箱列表行。</summary>
public sealed class MqOutboxOutDto
{
    /// <summary>主键。</summary>
    public decimal Id { get; set; }

    /// <summary>消息 ID。</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary>队列。</summary>
    public string Queue { get; set; } = string.Empty;

    /// <summary>消息类型。</summary>
    public string? MessageType { get; set; }

    /// <summary>状态（0 待发送 / 1 发送中 / 2 已发送 / 3 失败）。</summary>
    public int Status { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>下次重试时间。</summary>
    public DateTime NextRetryTime { get; set; }

    /// <summary>发送时间。</summary>
    public DateTime? PublishedTime { get; set; }

    /// <summary>最近错误。</summary>
    public string? LastError { get; set; }

    /// <summary>租户。</summary>
    public string? TenantId { get; set; }

    /// <summary>创建时间。</summary>
    public DateTime? CreatedTime { get; set; }
}

/// <summary>手动重投请求。</summary>
public sealed class MqOutboxRetryInDto
{
    /// <summary>指定要重投的行主键；为空表示把全部「失败（3）」与「发送中（1，疑似卡死）」的行复位。</summary>
    public List<decimal>? Ids { get; set; }
}

/// <summary>硬删请求（运维清理：发件箱行 + 对应收件箱行）。</summary>
public sealed class MqOutboxPurgeInDto
{
    /// <summary>要硬删的发件箱主键；为空表示不删任何行（避免误清空）。</summary>
    public List<decimal>? Ids { get; set; }
}

/// <summary>联调请求：往发件箱写一条演示消息。</summary>
public sealed class MqDemoEnqueueInDto
{
    /// <summary>演示文本。</summary>
    public string Text { get; set; } = "hello maomi.mq";

    /// <summary>演示数值。</summary>
    public int Number { get; set; } = 1;
}

/// <summary>发件箱列表请求。</summary>
public sealed class MqOutboxListInDto
{
    /// <summary>返回条数（1~200，默认 50）。</summary>
    public int Take { get; set; } = 50;
}
