using System.Collections.Concurrent;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 基于发件箱的实现：与业务写库同一个事务入 <c>SYS_OUTBOX</c>，由派发器投到分发队列。
/// </summary>
public sealed class OutboxMessageCenterPublisher(IOutboxPublisher outbox, ISqlSugarClient db) : IMessageCenterPublisher
{
    /// <summary>
    /// 「这个动作有没有绑定模板」的短缓存：BaseServiceT 的通用钩子会在每次新增/修改/删除后调用，
    /// 每次都查库太重；30 秒内的结果直接复用，配好模板后最多等半分钟生效。
    /// </summary>
    private static readonly ConcurrentDictionary<string, (bool Exists, DateTime At)> TemplateActionCache = new();

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async Task<MessageSendResultDto> PublishAsync(MessageSendRequest request, string? tenantId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenant = tenantId ?? (string.IsNullOrWhiteSpace(request.TenantCode) ? HttpContextHelper.TenantId : request.TenantCode!);
        if (string.IsNullOrWhiteSpace(tenant))
        {
            throw new InvalidOperationException("消息中心发送必须指定租户：外部接口请用带租户的接口令牌，内部接口请带登录态。");
        }

        var payload = new MessageDispatchPayload
        {
            TenantId = tenant,
            TemplateCode = Normalize(request.TemplateCode),
            Title = Normalize(request.Title),
            Content = Normalize(request.Content),
            Params = request.Params is null
                ? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string?>(request.Params, StringComparer.OrdinalIgnoreCase),
            UserIds = request.UserIds ?? [],
            Accounts = (request.Accounts ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList(),
            RoleIds = request.RoleIds ?? [],
            ChannelMask = request.ChannelMask,
            LinkPath = Normalize(request.LinkPath),
            LinkQuery = Normalize(request.LinkQuery),
            Source = Normalize(request.Source),
            EnqueuedTime = DateTime.Now
        };

        return await EnqueueAsync(payload, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<MessageSendResultDto> PublishActionAsync(
        string actionCode,
        IDictionary<string, string?>? parameters = null,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var action = Normalize(actionCode)
                     ?? throw new ArgumentException("按钮动作不能为空。", nameof(actionCode));

        var tenant = Normalize(tenantId) ?? HttpContextHelper.TenantId;
        if (string.IsNullOrWhiteSpace(tenant))
        {
            throw new InvalidOperationException("消息中心发送必须指定租户：内部接口请带登录态，后台任务请显式传租户。");
        }

        // 没人给这个动作配模板时直接跳过：BaseServiceT 的钩子会为所有 CRUD 调用，
        // 不拦一下就会给队列灌一堆永远没人消费的「空通知」。
        if (!await HasTemplateAsync(tenant, action, cancellationToken))
        {
            return new MessageSendResultDto();
        }

        var payload = new MessageDispatchPayload
        {
            TenantId = tenant,
            ActionCode = action,
            Source = action,
            Params = parameters is null
                ? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string?>(parameters, StringComparer.OrdinalIgnoreCase),
            EnqueuedTime = DateTime.Now
        };

        return await EnqueueAsync(payload, cancellationToken);
    }

    private async Task<MessageSendResultDto> EnqueueAsync(MessageDispatchPayload payload, CancellationToken cancellationToken)
    {
        // 发送人快照只能在入队时取：分发在消费者里跑，那时候已经没有登录态（HttpContext 为空）。
        // 取不到（后台任务、接口令牌、匿名调用）就保持 0/null，列表里显示「系统」。
        if (payload.SenderId <= 0)
        {
            var senderId = HttpContextHelper.UserId;
            if (senderId > 0)
            {
                var sender = await DbScope.ForPlatform(db.Queryable<SysUser>())
                    .Where(x => x.Id == senderId)
                    .FirstAsync(cancellationToken);
                payload.SenderId = senderId;
                payload.SenderName = string.IsNullOrWhiteSpace(sender?.NickName) ? sender?.UserName : sender.NickName;
            }
        }

        var messageId = await outbox.EnqueueAsync(
            MessageQueueNames.Dispatch,
            payload,
            MessageQueueNames.Exchange,
            MessageQueueNames.Dispatch,
            cancellationToken);

        return new MessageSendResultDto
        {
            MessageId = messageId,
            ReceiverCount = 0
        };
    }

    /// <summary>该租户（含平台全局模板）里有没有模板绑定这个动作；带 30 秒缓存。</summary>
    private async Task<bool> HasTemplateAsync(string tenantId, string actionCode, CancellationToken cancellationToken)
    {
        var key = tenantId + "|" + actionCode;
        if (TemplateActionCache.TryGetValue(key, out var cached) && DateTime.Now - cached.At < CacheTtl)
        {
            return cached.Exists;
        }

        // 一个动作可能同时绑在多个模板上（多动作模板：ActionCodes 里任一命中就算），
        // 所以不能只按 ActionCode 等值查，取回候选行后在内存里做多值匹配（模板量很小）。
        var candidates = await DbScope.ForPlatform(db.Queryable<SysMessageTemplate>())
            .Where(x => !x.IsDeleted
                        && (x.TenantId == tenantId
                            || x.TenantId == MessageChannelConfigResolver.PlatformTenant
                            || x.TenantId == null
                            || x.TenantId == ""))
            .Select(x => new { x.ActionCode, x.ActionCodes })
            .ToListAsync(cancellationToken);

        var exists = candidates.Any(x => MessageActionCodes.Matches(x.ActionCode, x.ActionCodes, actionCode));

        TemplateActionCache[key] = (exists, DateTime.Now);
        return exists;
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// <c>Messaging:Enabled=false</c> 时的占位实现：明确报错，而不是静默丢消息。
/// </summary>
public sealed class DisabledMessageCenterPublisher : IMessageCenterPublisher
{
    /// <inheritdoc />
    public Task<MessageSendResultDto> PublishAsync(MessageSendRequest request, string? tenantId = null, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("消息中心未启用：请先在 appsettings.json 的 Messaging 节设置 Enabled=true（依赖 RabbitMQ）。");

    /// <inheritdoc />
    public Task<MessageSendResultDto> PublishActionAsync(
        string actionCode,
        IDictionary<string, string?>? parameters = null,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("消息中心未启用：请先在 appsettings.json 的 Messaging 节设置 Enabled=true（依赖 RabbitMQ）。");
}
