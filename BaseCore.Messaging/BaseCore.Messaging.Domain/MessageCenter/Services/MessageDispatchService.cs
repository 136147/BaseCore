using System.Globalization;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 分发核心：解析模板与收件人（用户订阅优先、角色订阅兜底），渲染内容、写站内消息与发送日志，
/// 再按渠道把「一批发送日志 ID」投到各自的队列。
/// </summary>
/// <remarks>
/// 为什么要分两段（分发 → 渠道）：一条消息可能命中成百上千个收件人、多个渠道，
/// 在分发阶段把所有渠道的 API 都调一遍会让单个消费者又慢又难重试；拆开后每个渠道独立队列、
/// 独立重试与死信，某一个渠道故障不会拖住其它渠道。
/// </remarks>
public sealed class MessageDispatchService(
    ISqlSugarClient db,
    IOutboxPublisher outbox,
    ILogger<MessageDispatchService> logger)
{
    /// <summary>
    /// 「收件人没配邮箱/手机号」提醒消息的来源标记：既让「我的消息」能看出这条是系统提醒，
    /// 也用它做 24 小时内只提醒一次的去重条件。
    /// </summary>
    private const string AddressMissingSource = "sys.notify.addressMissing";

    /// <summary>分发一条发送请求，返回命中的收件人数。</summary>
    public async Task<int> DispatchAsync(MessageDispatchPayload payload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var tenantId = payload.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new InvalidOperationException("消息分发缺少租户编码。");
        }

        var template = await ResolveTemplateAsync(tenantId, payload.TemplateCode, payload.ActionCode, cancellationToken);
        var titleTemplate = payload.Title ?? template?.TitleTemplate ?? "系统通知";
        var contentTemplate = payload.Content ?? template?.ContentTemplate;
        var linkPathTemplate = payload.LinkPath ?? template?.LinkPath;
        var linkQueryTemplate = payload.LinkQuery ?? template?.LinkQuery;

        var (users, maskOf) = await ResolveRecipientsAsync(tenantId, payload.ActionCode, template?.Id ?? 0, payload, cancellationToken);
        if (users.Count == 0)
        {
            logger.LogInformation("[MessageCenter] 没有匹配的收件人，已忽略：tenant={TenantId} template={Template} action={Action}", tenantId, template?.Code, payload.ActionCode);
            return 0;
        }

        var messages = new List<SysMessage>();
        var logs = new List<SysMessageLog>();
        var batches = new Dictionary<MessageChannelType, List<decimal>>();
        // 没有邮箱/手机号的收件人：记下来，稍后给本人补一条站内信提醒，避免「邮件没收到也没人告诉他为什么」。
        var missingAddress = new Dictionary<decimal, (SysUser User, List<MessageChannelType> Channels)>();

        foreach (var user in users)
        {
            var mask = maskOf(user);
            if (payload.ChannelMask is > 0)
            {
                mask &= payload.ChannelMask.Value;
            }

            if (mask == 0)
            {
                continue;
            }

            var parameters = BuildParameters(user, tenantId, payload);
            var title = MessageTemplateRenderer.Render(titleTemplate, parameters);
            var content = MessageTemplateRenderer.Render(contentTemplate, parameters);
            var linkPath = RenderOrNull(linkPathTemplate, parameters);
            var linkQuery = RenderOrNull(linkQueryTemplate, parameters);
            var receiverName = user.NickName ?? user.UserName;

            decimal messageId = 0;
            if (MessageChannelMask.Has(mask, MessageChannelType.Internal))
            {
                messageId = YitIdHelper.NextId();
                messages.Add(new SysMessage
                {
                    Id = messageId,
                    TenantId = tenantId,
                    ReceiverId = user.Id,
                    ReceiverName = Truncate(receiverName, 50),
                    Title = Truncate(title, 200) ?? "系统通知",
                    Content = content,
                    TemplateId = template?.Id ?? 0,
                    SenderId = payload.SenderId > 0 ? payload.SenderId : null,
                    SenderName = Truncate(SenderNameOf(payload), 50),
                    LinkPath = Truncate(linkPath, 200),
                    LinkQuery = Truncate(linkQuery, 300),
                    IsRead = false,
                    SendTime = DateTime.Now,
                    Source = Truncate(payload.Source, 80),
                    CreatedTime = DateTime.Now
                });
            }

            foreach (var channel in MessageChannelMask.Channels(mask))
            {
                var (enabled, _) = await MessageChannelConfigResolver.ResolveAsync(db, tenantId, channel, cancellationToken);

                var log = new SysMessageLog
                {
                    Id = YitIdHelper.NextId(),
                    TenantId = tenantId,
                    MessageId = messageId,
                    TemplateId = template?.Id ?? 0,
                    SenderId = payload.SenderId > 0 ? payload.SenderId : null,
                    SenderName = Truncate(SenderNameOf(payload), 50),
                    Channel = (int)channel,
                    ReceiverId = user.Id,
                    ReceiverName = Truncate(receiverName, 50),
                    ReceiverAddress = Truncate(AddressOf(channel, user), 200),
                    Status = (int)MessageLogStatus.Pending,
                    RetryCount = 0,
                    NextRetryTime = DateTime.Now,
                    CreatedTime = DateTime.Now
                };

                if (!enabled)
                {
                    // 渠道未启用/未配置：直接落「异常」并写明原因，不占用队列重试次数。
                    log.Status = (int)MessageLogStatus.Failed;
                    log.LastError = $"渠道未启用或未配置：{channel}";
                    logs.Add(log);
                    continue;
                }

                // 收件人没有该渠道的地址（邮箱 / 手机号）：重试再多次也不会变好，直接落「异常」且**不排队**。
                // 不这样拦的话，每发一条通知就要白重试 3 次、再进渠道死信队列、再触发一封管理员告警邮件——
                // 「用户未配置有效邮箱」这条错误就是这么刷出来的。
                if (channel is MessageChannelType.Email or MessageChannelType.Sms
                    && string.IsNullOrWhiteSpace(log.ReceiverAddress))
                {
                    log.Status = (int)MessageLogStatus.Failed;
                    log.LastError = channel == MessageChannelType.Email
                        ? "收件人未配置有效邮箱，已跳过发送"
                        : "收件人未配置手机号，已跳过发送";
                    logs.Add(log);
                    if (!missingAddress.TryGetValue(user.Id, out var missing))
                    {
                        missingAddress[user.Id] = missing = (user, []);
                    }

                    if (!missing.Channels.Contains(channel))
                    {
                        missing.Channels.Add(channel);
                    }

                    continue;
                }

                logs.Add(log);
                if (!batches.TryGetValue(channel, out var ids))
                {
                    batches[channel] = ids = [];
                }

                ids.Add(log.Id);
            }
        }

        // 收件人没邮箱/手机号：库里那条日志已经是「异常」，但收件人从「我的消息」里什么也看不到。
        // 这里给本人补一条站内信（同一人 24 小时内只提醒一次），否则邮箱空着的账号永远不知道为什么收不到通知。
        if (missingAddress.Count > 0)
        {
            var receiverIds = missingAddress.Keys.ToList();
            var since = DateTime.Now.AddDays(-1);
            var reminded = await db.Queryable<SysMessage>()
                .Where(x => x.TenantId == tenantId && receiverIds.Contains(x.ReceiverId))
                .Where(x => x.Source == AddressMissingSource && x.CreatedTime >= since)
                .Select(x => x.ReceiverId)
                .ToListAsync(cancellationToken);

            foreach (var (receiverId, missing) in missingAddress)
            {
                if (reminded.Contains(receiverId))
                {
                    continue;
                }

                var names = string.Join("、", missing.Channels.Select(x => MessageChannelNames.Of((int)x)));
                messages.Add(new SysMessage
                {
                    Id = YitIdHelper.NextId(),
                    TenantId = tenantId,
                    ReceiverId = receiverId,
                    ReceiverName = Truncate(missing.User.NickName ?? missing.User.UserName, 50),
                    Title = Truncate($"请补充{names}地址，否则收不到通知", 200) ?? "请补充通知地址",
                    Content = $"你有一条通知（{Truncate(titleTemplate, 60)}）需要通过{names}发送，但你的账号还没有配置对应的地址，所以没有发出去。"
                              + "请到「个人中心」补充邮箱/手机号，或联系管理员在「系统管理 → 用户」里补上。",
                    TemplateId = 0,
                    SenderId = null,
                    SenderName = "系统",
                    IsRead = false,
                    SendTime = DateTime.Now,
                    Source = AddressMissingSource,
                    CreatedTime = DateTime.Now
                });
            }
        }

        if (messages.Count > 0)
        {
            await db.Insertable(messages).ExecuteCommandAsync(cancellationToken);
        }

        if (logs.Count > 0)
        {
            await db.Insertable(logs).ExecuteCommandAsync(cancellationToken);
        }

        foreach (var (channel, logIds) in batches)
        {
            var queue = MessageQueueNames.Of(channel);
            await outbox.EnqueueAsync(
                queue,
                new MessageChannelBatch
                {
                    TenantId = tenantId,
                    Channel = (int)channel,
                    LogIds = logIds,
                    EnqueuedTime = DateTime.Now
                },
                MessageQueueNames.Exchange,
                queue,
                cancellationToken);
        }

        logger.LogInformation(
            "[MessageCenter] 消息已分发：tenant={TenantId} template={Template} receivers={Receivers} messages={Messages} logs={Logs} batches={Batches}",
            tenantId, template?.Code, users.Count, messages.Count, logs.Count, batches.Count);

        return users.Count;
    }

    private async Task<SysMessageTemplate?> ResolveTemplateAsync(
        string tenantId,
        string? templateCode,
        string? actionCode,
        CancellationToken cancellationToken)
    {
        templateCode = Normalize(templateCode);
        actionCode = Normalize(actionCode);
        if (templateCode is null && actionCode is null)
        {
            return null;
        }

        // 租户模板 + 平台模板（TenantId 为空/PLATFORM 的全局模板）一起查，优先租户自己的。
        var query = DbScope.ForPlatform(db.Queryable<SysMessageTemplate>())
            .Where(x => !x.IsDeleted
                        && (x.TenantId == tenantId || x.TenantId == MessageChannelConfigResolver.PlatformTenant || x.TenantId == null || x.TenantId == ""));

        if (templateCode is not null)
        {
            query = query.Where(x => x.Code == templateCode);
        }
        else if (actionCode is not null)
        {
            // 按按钮动作找模板：这是「通用订阅」的主路径，业务代码只说发生了哪个动作。
            // 一个模板可以绑多个动作（ActionCodes 是 JSON 数组），SQL 里没法跨数组做等值匹配，
            // 所以先把候选模板取回来再在内存里按动作码过滤（模板量很小）。
            var actionRows = await query.ToListAsync(cancellationToken);
            var matched = actionRows
                .Where(x => MessageActionCodes.Matches(x.ActionCode, x.ActionCodes, actionCode))
                .ToList();

            return matched.FirstOrDefault(x => x.TenantId == tenantId) ?? matched.FirstOrDefault();
        }

        var rows = await query.ToListAsync(cancellationToken);
        return rows.FirstOrDefault(x => x.TenantId == tenantId) ?? rows.FirstOrDefault();
    }

    private async Task<(List<SysUser> Users, Func<SysUser, int> MaskOf)> ResolveRecipientsAsync(
        string tenantId,
        string? actionCode,
        decimal templateId,
        MessageDispatchPayload payload,
        CancellationToken cancellationToken)
    {
        // 指定了用户（ID/账号）：不再看订阅，按请求渠道发（默认站内）。
        var explicitIds = payload.UserIds.Distinct().ToList();
        var accounts = payload.Accounts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // 平台用户的 SYS_USER.TenantId 可能是空串（"平台管理员"就是空），只按 PLATFORM 等值查会漏掉他们。
        var isPlatformTenant = tenantId == "PLATFORM";
        if (explicitIds.Count > 0 || accounts.Count > 0)
        {
            var query = DbScope.ForPlatform(db.Queryable<SysUser>())
                .Where(x => !x.IsDeleted && x.IsEnabled);
            query = isPlatformTenant
                ? query.Where(x => x.TenantId == tenantId || x.TenantId == null || x.TenantId == "")
                : query.Where(x => x.TenantId == tenantId);
            if (explicitIds.Count > 0 && accounts.Count > 0)
            {
                query = query.Where(x => explicitIds.Contains(x.Id) || accounts.Contains(x.UserName!));
            }
            else if (explicitIds.Count > 0)
            {
                query = query.Where(x => explicitIds.Contains(x.Id));
            }
            else
            {
                query = query.Where(x => accounts.Contains(x.UserName!));
            }

            var users = await query.ToListAsync(cancellationToken);
            return (users, _ => payload.ChannelMask ?? MessageChannelMask.InternalOnly);
        }

        // 没指定收件人：按「模板」找订阅配置主表，再取订阅人子表。
        // 模板由动作/主题解析出来，所以模板是唯一入口；旧结构（一行一个订阅人）已由 DBInit 迁成主子表。
        var masters = templateId > 0
            ? await DbScope.ForPlatform(db.Queryable<SysMessageSubscription>())
                .Where(x => !x.IsDeleted && x.IsEnabled && x.TenantId == tenantId && x.SubscriberId == 0 && x.TemplateId == templateId)
                .ToListAsync(cancellationToken)
            : [];

        if (masters.Count == 0)
        {
            return ([], _ => 0);
        }

        var masterIds = masters.Select(x => x.Id).ToList();
        var masterMasks = masters.ToDictionary(x => x.Id, x => x.ChannelMask);
        var targets = await db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && masterIds.Contains(x.MstId))
            .ToListAsync(cancellationToken);
        if (targets.Count == 0)
        {
            return ([], _ => 0);
        }

        // 同一条订阅下同一订阅人可能来自多条（理论上已去重），按主表渠道掩码按位或。
        var userMasks = targets
            .Where(x => x.SubscriberType == (int)MessageSubscriberType.User)
            .GroupBy(x => x.SubscriberId)
            .ToDictionary(g => g.Key, g => g.Aggregate(0, (mask, item) => mask | masterMasks.GetValueOrDefault(item.MstId)));

        var roleMasks = targets
            .Where(x => x.SubscriberType == (int)MessageSubscriberType.Role)
            .GroupBy(x => x.SubscriberId)
            .ToDictionary(g => g.Key, g => g.Aggregate(0, (mask, item) => mask | masterMasks.GetValueOrDefault(item.MstId)));

        var roleIds = roleMasks.Keys.ToList();
        // 角色成员同样分两张表：平台租户的角色是 PLAT_ROLE（成员在 PLAT_ROLE_USER），
        // 租户角色是 SYS_ROLE（成员在 SYS_ROLE_USER 且带 TenantId）。混用会发错人或一个都发不出去。
        var roleUserPairs = new List<(decimal RoleId, decimal UserId)>();
        if (roleIds.Count > 0)
        {
            if (isPlatformTenant)
            {
                var platformRoleUsers = await DbScope.ForPlatform(db.Queryable<PlatRoleUser>())
                    .Where(x => roleIds.Contains(x.RoleId))
                    .ToListAsync(cancellationToken);
                roleUserPairs.AddRange(platformRoleUsers.Select(x => (x.RoleId, x.UserId)));
            }
            else
            {
                var tenantRoleUsers = await DbScope.ForPlatform(db.Queryable<SysRoleUser>())
                    .Where(x => x.TenantId == tenantId && roleIds.Contains(x.RoleId))
                    .ToListAsync(cancellationToken);
                roleUserPairs.AddRange(tenantRoleUsers.Select(x => (x.RoleId, x.UserId)));
            }
        }

        var roleMaskByUser = new Dictionary<decimal, int>();
        foreach (var pair in roleUserPairs)
        {
            var mask = roleMasks[pair.RoleId];
            roleMaskByUser[pair.UserId] = roleMaskByUser.GetValueOrDefault(pair.UserId) | mask;
        }

        var userIds = userMasks.Keys.Concat(roleMaskByUser.Keys).Distinct().ToList();
        if (userIds.Count == 0)
        {
            return ([], _ => 0);
        }

        var recipientQuery = DbScope.ForPlatform(db.Queryable<SysUser>())
            .Where(x => !x.IsDeleted && x.IsEnabled && userIds.Contains(x.Id));
        recipientQuery = isPlatformTenant
            ? recipientQuery.Where(x => x.TenantId == tenantId || x.TenantId == null || x.TenantId == "")
            : recipientQuery.Where(x => x.TenantId == tenantId);
        var recipients = await recipientQuery.ToListAsync(cancellationToken);

        return (recipients, user => userMasks.TryGetValue(user.Id, out var mask) ? mask : roleMaskByUser.GetValueOrDefault(user.Id));
    }

    private static int EffectiveMask(int channelMask)
        => channelMask <= 0 ? MessageChannelMask.InternalOnly : channelMask;

    private static string? AddressOf(MessageChannelType channel, SysUser user) => channel switch
    {
        MessageChannelType.Email => user.Email,
        MessageChannelType.Sms => user.Phone,
        _ => null
    };

    private static Dictionary<string, string?> BuildParameters(SysUser user, string tenantId, MessageDispatchPayload payload)
    {
        var parameters = new Dictionary<string, string?>(payload.Params, StringComparer.OrdinalIgnoreCase)
        {
            ["receiverName"] = user.NickName ?? user.UserName,
            ["receiverId"] = user.Id.ToString(CultureInfo.InvariantCulture),
            ["userName"] = user.UserName,
            ["senderName"] = SenderNameOf(payload) ?? "系统",
            ["tenantId"] = tenantId,
            ["now"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        };
        return parameters;
    }

    /// <summary>
    /// 发送人显示名：入队时已经查过 SYS_USER 存了昵称快照；没取到就留空，
    /// 列表按「发送人为空 = 系统发送」显示「系统」，不在这里造中文常量（模板参数里也要用）。
    /// </summary>
    private static string? SenderNameOf(MessageDispatchPayload payload)
        => payload.SenderId > 0 ? Normalize(payload.SenderName) : null;

    private static string? RenderOrNull(string? template, IReadOnlyDictionary<string, string?> parameters)
    {
        if (string.IsNullOrEmpty(template))
        {
            return null;
        }

        var rendered = MessageTemplateRenderer.Render(template, parameters);
        // 跳转地址/查询串里的占位符必须全部落地：参数里没有的键（旧模板、手改过的列、没配的参数）
        // 若原样留在链接上，点进去就是 ?userCode={userCode}。正文模板仍保留原样便于排查，链接这里清空。
        return rendered.Replace("{", string.Empty).Replace("}", string.Empty);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
