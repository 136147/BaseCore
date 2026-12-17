using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using StackExchange.Redis;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 消息中心队列名常量。
/// </summary>
/// <remarks>
/// <para>
/// 与系统日志队列（<c>basecore.log</c>）同样的命名规则：<c>basecore.message</c> 前缀，队列名一旦上线就是契约。
/// </para>
/// <para>
/// 拓扑：独立直连交换机 <see cref="Exchange"/>，每个渠道一条队列（便于按渠道单独限流/扩容/排查），
/// 外加一条分发队列（先入队，由消费者解析订阅、再按渠道分流）；死信队列同样**一渠道一条**，
/// 自动死信与人工转入都投到本渠道那条，不同渠道的失败消息不会混在一起。
/// 信道消息不一定逐条投递：分发消费者按「渠道 + 一批日志 ID」聚合成一条消息，减少 RabbitMQ 往返。
/// </para>
/// </remarks>
public static class MessageQueueNames
{
    /// <summary>消息中心专用交换机（direct）。</summary>
    public const string Exchange = "basecore.message";

    /// <summary>分发队列：收到一条发送请求后解析订阅、渲染模板、写日志。</summary>
    public const string Dispatch = "basecore.message.dispatch";

    /// <summary>站内信渠道队列。</summary>
    public const string Internal = "basecore.message.internal";

    /// <summary>企业微信渠道队列。</summary>
    public const string WeCom = "basecore.message.wecom";

    /// <summary>飞书渠道队列。</summary>
    public const string Feishu = "basecore.message.feishu";

    /// <summary>钉钉渠道队列。</summary>
    public const string DingTalk = "basecore.message.dingtalk";

    /// <summary>短信渠道队列。</summary>
    public const string Sms = "basecore.message.sms";

    /// <summary>邮件渠道队列。</summary>
    public const string Email = "basecore.message.email";

    /// <summary>分发队列的死信队列。</summary>
    public const string DispatchDeadLetter = "basecore.message.dispatch.dlq";

    /// <summary>站内信渠道死信队列。</summary>
    public const string InternalDeadLetter = "basecore.message.internal.dlq";

    /// <summary>企业微信渠道死信队列。</summary>
    public const string WeComDeadLetter = "basecore.message.wecom.dlq";

    /// <summary>飞书渠道死信队列。</summary>
    public const string FeishuDeadLetter = "basecore.message.feishu.dlq";

    /// <summary>钉钉渠道死信队列。</summary>
    public const string DingTalkDeadLetter = "basecore.message.dingtalk.dlq";

    /// <summary>短信渠道死信队列。</summary>
    public const string SmsDeadLetter = "basecore.message.sms.dlq";

    /// <summary>邮件渠道死信队列。</summary>
    public const string EmailDeadLetter = "basecore.message.email.dlq";

    /// <summary>全部正常队列（拓扑初始化用）。</summary>
    public static readonly string[] All =
    [
        Dispatch, Internal, WeCom, Feishu, DingTalk, Sms, Email
    ];

    /// <summary>
    /// 全部死信队列：一个渠道一条，避免不同渠道的失败消息混在一处。
    /// </summary>
    /// <remarks>
    /// <para>这些队列由死信消费者（<c>MessageDeadLetterConsumerBase</c> 的 7 个子类）声明并常驻消费：
    /// Maomi.MQ 启动即按 <c>ConsumerBaseService.InitQueueAsync</c> 的固定口径声明
    /// （<c>durable=true / exclusive=false / autoDelete=false</c>），所以队列参数只有这一份来源。</para>
    /// <para>正因为有人消费，管控台上这些队列的深度**不再代表积压**——消息进队列后几秒内就被取走
    /// （成功即 ACK，重试耗尽由 <c>FallbackAsync</c> 明确 ACK 并写 error 文件日志）。
    /// 想知道「最近有哪些死信、处理到哪一步」，看 <c>SYS_MESSAGE_LOG</c> 里状态 4 的行，
    /// 而不是看队列深度；2026-11-15 之前的做法是「故意不挂消费者、让消息停在队列里供人工查看 + 重投」，
    /// 代价是多副本下 ACK 前崩溃会重复告警、拿不到 prefetch 背压（见 docs 2026-11-15 分析 §9.3）。</para>
    /// </remarks>
    public static readonly string[] AllDeadLetters =
    [
        DispatchDeadLetter, InternalDeadLetter, WeComDeadLetter, FeishuDeadLetter,
        DingTalkDeadLetter, SmsDeadLetter, EmailDeadLetter
    ];

    /// <summary>取渠道对应的队列名。</summary>
    public static string Of(MessageChannelType channel) => channel switch
    {
        MessageChannelType.Internal => Internal,
        MessageChannelType.WeCom => WeCom,
        MessageChannelType.Feishu => Feishu,
        MessageChannelType.DingTalk => DingTalk,
        MessageChannelType.Sms => Sms,
        MessageChannelType.Email => Email,
        _ => Internal
    };

    /// <summary>取渠道对应的死信队列名。</summary>
    public static string DeadLetterOf(MessageChannelType channel) => channel switch
    {
        MessageChannelType.Internal => InternalDeadLetter,
        MessageChannelType.WeCom => WeComDeadLetter,
        MessageChannelType.Feishu => FeishuDeadLetter,
        MessageChannelType.DingTalk => DingTalkDeadLetter,
        MessageChannelType.Sms => SmsDeadLetter,
        MessageChannelType.Email => EmailDeadLetter,
        _ => InternalDeadLetter
    };
}

/// <summary>
/// 分发消息载荷：调用方只描述「发什么、给谁」，收件人解析留给消费者异步做。
/// </summary>
public sealed class MessageDispatchPayload
{
    /// <summary>租户编码（消息队列按租户区分：载荷里必须带）。</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>模板编码。</summary>
    public string? TemplateCode { get; set; }

    /// <summary>按钮动作（权限码，如 plat_tenant:add）：按动作找模板与订阅，业务代码不写死模板。</summary>
    public string? ActionCode { get; set; }

    /// <summary>发送人用户 ID（入队时取自登录态；0 = 系统发送）。</summary>
    public decimal SenderId { get; set; }

    /// <summary>发送人昵称快照（入队时查 SYS_USER；空 = 系统发送，列表显示「系统」）。</summary>
    public string? SenderName { get; set; }

    /// <summary>直接指定标题（不走模板时用）。</summary>
    public string? Title { get; set; }

    /// <summary>直接指定正文。</summary>
    public string? Content { get; set; }

    /// <summary>模板参数。</summary>
    public Dictionary<string, string?> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>指定用户。</summary>
    public List<decimal> UserIds { get; set; } = [];

    /// <summary>指定用户账号。</summary>
    public List<string> Accounts { get; set; } = [];

    /// <summary>指定角色。</summary>
    public List<decimal> RoleIds { get; set; } = [];

    /// <summary>渠道掩码（null = 按订阅）。</summary>
    public int? ChannelMask { get; set; }

    /// <summary>跳转路径。</summary>
    public string? LinkPath { get; set; }

    /// <summary>跳转查询串。</summary>
    public string? LinkQuery { get; set; }

    /// <summary>来源。</summary>
    public string? Source { get; set; }

    /// <summary>入队时间。</summary>
    public DateTime EnqueuedTime { get; set; } = DateTime.Now;
}

/// <summary>
/// 渠道发送批次：一个渠道一条队列消息，里面是一批发送日志 ID。
/// </summary>
public sealed class MessageChannelBatch
{
    /// <summary>租户编码。</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>渠道（<see cref="MessageChannelType"/>）。</summary>
    public int Channel { get; set; }

    /// <summary>本批要发送的发送日志 ID。</summary>
    public List<decimal> LogIds { get; set; } = [];

    /// <summary>入队时间。</summary>
    public DateTime EnqueuedTime { get; set; } = DateTime.Now;
}

/// <summary>
/// 死信载荷：自动死信（重试耗尽）与人工转入都投到 <see cref="MessageQueueNames.DeadLetterOf"/> 那条渠道死信队列。
/// </summary>
/// <remarks>
/// 队列里就存这份 JSON：运维在 RabbitMQ 管控台点开消息即可看到租户、日志 ID 与失败原因，
/// 需要重投时按 <see cref="LogIds"/> 在「消息日志」里点「重试」即可（重试会重新写一条发件箱行）。
/// </remarks>
public sealed class MessageDeadLetterPayload
{
    /// <summary>来源队列。</summary>
    public string SourceQueue { get; set; } = string.Empty;

    /// <summary>渠道。</summary>
    public int Channel { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>失败的发送日志 ID。</summary>
    public List<decimal> LogIds { get; set; } = [];

    /// <summary>最后一次失败原因。</summary>
    public string? Error { get; set; }

    /// <summary>转投时间。</summary>
    public DateTime DeadLetteredTime { get; set; } = DateTime.Now;
}

/// <summary>
/// 渠道配置（<see cref="SysMessageChannel.ConfigJson"/> 反序列化的目标）。
/// </summary>
/// <remarks>
/// 一个类装下所有渠道的字段：各渠道只用自己那几项，界面按渠道渲染对应的输入框。
/// 字段名即 JSON 键，大小写不敏感。
/// </remarks>
public sealed class MessageChannelConfig
{
    /// <summary>Webhook 地址（企微/飞书/钉钉群机器人、短信网关通用）。</summary>
    public string? WebhookUrl { get; set; }

    /// <summary>签名密钥（钉钉加签、飞书签名校验）。</summary>
    public string? Secret { get; set; }

    /// <summary>API 基址（应用模式/短信网关）。</summary>
    public string? ApiUrl { get; set; }

    /// <summary>应用 ID（飞书/钉钉/短信网关）。</summary>
    public string? AppId { get; set; }

    /// <summary>应用密钥。</summary>
    public string? AppSecret { get; set; }

    /// <summary>企业 ID（企业微信）。</summary>
    public string? CorpId { get; set; }

    /// <summary>企业密钥（企业微信）。</summary>
    public string? CorpSecret { get; set; }

    /// <summary>应用 AgentId（企业微信）。</summary>
    public string? AgentId { get; set; }

    /// <summary>短信网关令牌。</summary>
    public string? SmsToken { get; set; }

    /// <summary>SMTP 主机。</summary>
    public string? SmtpHost { get; set; }

    /// <summary>SMTP 端口（默认 587 = STARTTLS；465 是隐式 TLS，System.Net.Mail 用不了，发送时会自动改走 587）。</summary>
    public int SmtpPort { get; set; } = 587;

    /// <summary>SMTP 账号。</summary>
    public string? SmtpUser { get; set; }

    /// <summary>SMTP 密码/授权码。</summary>
    public string? SmtpPassword { get; set; }

    /// <summary>发件人地址（空 = 用 SMTP 账号）。</summary>
    public string? From { get; set; }

    /// <summary>发件人显示名。</summary>
    public string? FromName { get; set; }

    /// <summary>是否使用 SSL（默认 true）。</summary>
    public bool UseSsl { get; set; } = true;

    /// <summary>管理员收件邮箱（死信告警用；空 = 从租户管理员账号里取）。</summary>
    public string? AdminEmail { get; set; }
}

/// <summary>单条消息的发送上下文。</summary>
public sealed class MessageSendContext
{
    /// <summary>租户编码。</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>收件人用户 ID。</summary>
    public decimal ReceiverId { get; set; }

    /// <summary>收件人昵称。</summary>
    public string? ReceiverName { get; set; }

    /// <summary>接收地址（邮箱/手机号/渠道用户 ID）。</summary>
    public string? ReceiverAddress { get; set; }

    /// <summary>标题。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>正文。</summary>
    public string? Content { get; set; }

    /// <summary>跳转路径。</summary>
    public string? LinkPath { get; set; }

    /// <summary>跳转查询串。</summary>
    public string? LinkQuery { get; set; }

    /// <summary>站内消息 ID（站内渠道用）。</summary>
    public decimal MessageId { get; set; }

    /// <summary>渠道。</summary>
    public int Channel { get; set; }

    /// <summary>渠道配置。</summary>
    public MessageChannelConfig Config { get; set; } = new();
}

/// <summary>渠道发送结果。</summary>
public sealed class MessageSendOutcome
{
    /// <summary>是否成功。</summary>
    public bool Success { get; set; }

    /// <summary>渠道回执 ID。</summary>
    public string? ExternalId { get; set; }

    /// <summary>失败原因。</summary>
    public string? Error { get; set; }

    /// <summary>成功。</summary>
    public static MessageSendOutcome Ok(string? externalId = null) => new() { Success = true, ExternalId = externalId };

    /// <summary>失败。</summary>
    public static MessageSendOutcome Fail(string? error) => new() { Success = false, Error = error };
}

/// <summary>渠道发送器（抽象工厂的产品）。</summary>
public interface IMessageChannelSender
{
    /// <summary>本实现负责的渠道。</summary>
    MessageChannelType Channel { get; }

    /// <summary>发送一条消息。</summary>
    Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default);
}

/// <summary>渠道发送器工厂：按渠道取实现，新增渠道只需新增实现并注册。</summary>
public interface IMessageChannelFactory
{
    /// <summary>取渠道实现（未注册返回 null）。</summary>
    IMessageChannelSender? Get(MessageChannelType channel);
}

/// <summary>
/// 模板渲染：把 <c>{参数名}</c> 替换成业务数据，参数名大小写不敏感。
/// </summary>
public static class MessageTemplateRenderer
{
    /// <summary>渲染模板；未提供的参数保持原样，便于排查缺字段。</summary>
    public static string Render(string? template, IReadOnlyDictionary<string, string?>? parameters)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        if (parameters is null || parameters.Count == 0)
        {
            return template;
        }

        var result = template;
        foreach (var (key, value) in parameters)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            result = result.Replace("{" + key + "}", value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        // 业务参数里往往只有实体本身的字段名（code/name/id…），但页面列设置/跳转查询串里写的是
        // 「用户名」列那种带前缀的键（userCode、tenantCode）。这里按「占位符以参数键结尾」做一次
        // 后缀别名兜底（取最长键，code 不会抢在 userCode 前面），否则 {userCode} 会原样留在跳转地址上。
        var aliasKeys = parameters
            .Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .OrderByDescending(x => x.Key!.Length)
            .ToList();
        result = System.Text.RegularExpressions.Regex.Replace(
            result,
            "\\{([A-Za-z_][A-Za-z0-9_]*)\\}",
            match =>
            {
                var token = match.Groups[1].Value;
                if (parameters.ContainsKey(token))
                {
                    return match.Value;
                }

                var hit = aliasKeys.FirstOrDefault(x =>
                    token.Length > x.Key!.Length
                    && token.EndsWith(x.Key!, StringComparison.OrdinalIgnoreCase));
                return hit.Key is null ? match.Value : hit.Value ?? string.Empty;
            });

        return result;
    }
}

/// <summary>
/// 渠道临时授权缓存（Redis）：企业微信/飞书/钉钉的 access_token 有有效期，按租户 + 渠道缓存，
/// key 形如 <c>msg:token:{tenant}:{channel}:{appKey}</c>；Redis 不可用时退化为每次现取。
/// </summary>
public sealed class MessageChannelTokenCache
{
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<MessageChannelTokenCache> _logger;

    /// <summary>构造。</summary>
    public MessageChannelTokenCache(IConnectionMultiplexer? redis, ILogger<MessageChannelTokenCache> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    /// <summary>取缓存；没有就调用 <paramref name="factory"/> 现取并回写。</summary>
    public async Task<string?> GetOrCreateAsync(
        string tenantId,
        MessageChannelType channel,
        string appKey,
        Func<CancellationToken, Task<(string? Token, int ExpiresIn)>> factory,
        CancellationToken cancellationToken = default)
    {
        // 2026-11：带应用前缀（AppKeyScope），同机多应用共库时不会共用同一个渠道令牌缓存。
        var key = AppKeyScope.Scope($"msg:token:{(string.IsNullOrWhiteSpace(tenantId) ? "PLATFORM" : tenantId)}:{(int)channel}:{appKey}");

        if (_redis is not null)
        {
            try
            {
                var cached = await _redis.GetDatabase().StringGetAsync(key);
                if (cached.HasValue)
                {
                    return cached.ToString();
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[MessageCenter] 读取渠道令牌缓存失败，改为现取：{Key}", key);
            }
        }

        var (token, expiresIn) = await factory(cancellationToken);
        if (!string.IsNullOrWhiteSpace(token) && _redis is not null)
        {
            try
            {
                var ttl = TimeSpan.FromSeconds(Math.Max(60, expiresIn - 120));
                await _redis.GetDatabase().StringSetAsync(key, token, ttl);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[MessageCenter] 写入渠道令牌缓存失败：{Key}", key);
            }
        }

        return token;
    }
}
