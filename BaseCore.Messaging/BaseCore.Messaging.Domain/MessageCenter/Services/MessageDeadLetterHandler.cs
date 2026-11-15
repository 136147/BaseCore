using LogHelper;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 死信处理器：消息进了 <c>basecore.message.*.dlq</c> 之后「该怎么办」的统一入口。
/// </summary>
/// <remarks>
/// 队列只负责「停住」消息，真正要做的事（告警、补发、转工单）都在这里：
/// 默认实现 <see cref="MessageDeadLetterAdminAlertHandler"/> 给平台/租户配置的管理员邮箱发一封告警邮件；
/// 某个渠道要特殊处理（比如短信死信改发工单、邮件死信改发企微），继承 <see cref="MessageDeadLetterHandlerBase"/>
/// 覆盖 <see cref="MessageDeadLetterHandlerBase.HandleAsync"/> 或只换标题/正文，再把 <see cref="Channel"/>
/// 指定成那个渠道并注册即可——死信消费者（<see cref="MessageDeadLetterConsumerBase"/>）会优先挑渠道专属的处理器，
/// 挑不到才回落 <see cref="Channel"/> 为 <c>null</c> 的兜底实现。
/// </remarks>
public interface IMessageDeadLetterHandler
{
    /// <summary>负责的渠道；<c>null</c> = 兜底处理所有渠道（含分发队列的 <c>Channel = -1</c>）。</summary>
    MessageChannelType? Channel { get; }

    /// <summary>处理一条死信。</summary>
    Task HandleAsync(MessageDeadLetterPayload payload, CancellationToken cancellationToken = default);
}

/// <summary>
/// 死信处理器基类：默认行为 = 给管理员邮箱发告警邮件（平台配置 / 租户配置的「管理员邮箱」）。
/// </summary>
/// <remarks>
/// <para>邮箱地址来源按优先级：<c>SYS_MESSAGE_CHANNEL</c> 邮件配置里显式填的「管理员邮箱」（租户行覆盖平台行）
/// → 平台超级管理员 / 租户管理员角色下所有带邮箱的账号。两者都取不到就只打日志（死信仍在库里与文件日志里）。</para>
/// <para>邮件本身走「邮件渠道」，所以邮件渠道没启用或没配 SMTP 时发不出去——这是有意为之：
/// 不能让死信处理器再依赖一套独立的 SMTP 配置；发不出去时告警落在 <c>LogSaveHelper</c> 与
/// 「消息中心 → 消息日志」里，运维照样能看到。</para>
/// </remarks>
public abstract class MessageDeadLetterHandlerBase : IMessageDeadLetterHandler
{
    /// <summary>一次告警最多发的收件人数（防止某个租户管理员角色里挂了几百个账号）。</summary>
    protected const int MaxAddresses = 10;

    /// <summary>构造。</summary>
    protected MessageDeadLetterHandlerBase(ISqlSugarClient db, IMessageChannelFactory factory, ILogger logger)
    {
        Db = db;
        Factory = factory;
        Logger = logger;
    }

    /// <summary>数据库。</summary>
    protected ISqlSugarClient Db { get; }

    /// <summary>渠道发送器工厂。</summary>
    protected IMessageChannelFactory Factory { get; }

    /// <summary>日志。</summary>
    protected ILogger Logger { get; }

    /// <inheritdoc />
    public abstract MessageChannelType? Channel { get; }

    /// <summary>是否由本处理器负责某个渠道编码（分发队列是 -1，只有兜底实现接）。</summary>
    public bool CanHandle(int channel) => Channel is null || (int)Channel == channel;

    /// <inheritdoc />
    public virtual async Task HandleAsync(MessageDeadLetterPayload payload, CancellationToken cancellationToken = default)
    {
        var tenantId = string.IsNullOrWhiteSpace(payload.TenantId)
            ? MessageChannelConfigResolver.PlatformTenant
            : payload.TenantId.Trim();

        var (enabled, config) = await MessageChannelConfigResolver.ResolveAsync(Db, tenantId, MessageChannelType.Email, cancellationToken);
        if (!enabled)
        {
            Logger.LogWarning(
                "[消息中心] 死信未告警：租户 {Tenant} 的邮件渠道未启用（死信仍在队列与消息日志里）", tenantId);
            return;
        }

        var sender = Factory.Get(MessageChannelType.Email);
        if (sender is null)
        {
            Logger.LogWarning("[消息中心] 死信未告警：没有注册邮件渠道发送器");
            return;
        }

        var addresses = await ResolveAdminAddressesAsync(tenantId, config, cancellationToken);
        if (addresses.Count == 0)
        {
            Logger.LogWarning(
                "[消息中心] 死信未告警：租户 {Tenant} 没有可用的管理员邮箱（渠道配置或管理员账号里都没填）", tenantId);
            return;
        }

        var subject = BuildSubject(payload);
        var content = BuildContent(payload, tenantId);
        var sent = 0;

        foreach (var address in addresses)
        {
            try
            {
                var outcome = await sender.SendAsync(
                    new MessageSendContext
                    {
                        TenantId = tenantId,
                        ReceiverAddress = address,
                        Title = subject,
                        Content = content,
                        Config = config,
                        Channel = (int)MessageChannelType.Email
                    },
                    cancellationToken);

                if (outcome.Success)
                {
                    sent++;
                }
                else
                {
                    Logger.LogWarning(
                        "[消息中心] 死信告警邮件被拒：tenant={Tenant} to={Address} error={Error}", tenantId, address, outcome.Error);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "[消息中心] 死信告警邮件发送失败：tenant={Tenant} to={Address}", tenantId, address);
            }
        }

        Logger.LogWarning(
            "[消息中心] 死信已告警：queue={Queue} tenant={Tenant} channel={Channel} logs={LogIds} → {Sent}/{Total} 个管理员邮箱",
            payload.SourceQueue, tenantId, MessageChannelNames.Of(payload.Channel), string.Join(',', payload.LogIds), sent, addresses.Count);

        if (sent == 0)
        {
            LogSaveHelper.LogSaveError(
                $"[消息中心死信] 告警邮件全部失败（tenant={tenantId}，channel={payload.Channel}，logs={string.Join(',', payload.LogIds)}）：{payload.Error}",
                string.Empty);
        }
    }

    /// <summary>告警邮件标题（渠道专属处理器可以只换这一句）。</summary>
    protected virtual string BuildSubject(MessageDeadLetterPayload payload)
        => $"【消息中心】{MessageChannelNames.Of(payload.Channel)}渠道有消息转入死信";

    /// <summary>告警邮件正文。</summary>
    protected virtual string BuildContent(MessageDeadLetterPayload payload, string tenantId)
    {
        var logIds = payload.LogIds.Count == 0 ? "（无关联日志行）" : string.Join(',', payload.LogIds);
        return $"""
                租户：{tenantId}
                渠道：{MessageChannelNames.Of(payload.Channel)}
                死信时间：{payload.DeadLetteredTime:yyyy-MM-dd HH:mm:ss}
                日志编号：{logIds}
                失败原因：{payload.Error ?? "（未记录）"}

                这些消息已经置为「死信」，不会再自动重试。请到「消息中心 → 消息日志」按上面的编号查看并决定重试或放弃；
                死信只由「连续发送失败、重试次数用尽」自动产生（没有人工入口），本邮件是它唯一的主动提醒。
                """;
    }

    /// <summary>
    /// 解析管理员收件人：先渠道配置里的「管理员邮箱」，再按角色兜底（平台 = 超级管理员，租户 = 租户管理员）。
    /// </summary>
    protected virtual async Task<List<string>> ResolveAdminAddressesAsync(
        string tenantId,
        MessageChannelConfig config,
        CancellationToken cancellationToken)
    {
        var addresses = new List<string>(MaxAddresses);
        AddAddress(addresses, config.AdminEmail);

        var userIds = await ResolveAdminUserIdsAsync(tenantId, cancellationToken);
        if (userIds.Count > 0)
        {
            var emails = await Db.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => userIds.Contains(x.Id) && !x.IsDeleted && x.Email != null && x.Email != "")
                .OrderBy(x => x.CreatedTime)
                .Select(x => x.Email)
                .ToListAsync(cancellationToken);

            foreach (var email in emails)
            {
                AddAddress(addresses, email);
            }
        }

        return addresses;
    }

    /// <summary>平台查「超级管理员」角色下的人，租户查「租户管理员 / 管理员」角色下的人。</summary>
    protected virtual async Task<List<decimal>> ResolveAdminUserIdsAsync(string tenantId, CancellationToken cancellationToken)
    {
        if (tenantId == MessageChannelConfigResolver.PlatformTenant)
        {
            var roleIds = await Db.Queryable<PlatRole>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.IsSuperAdmin)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            return roleIds.Count == 0
                ? []
                : await Db.Queryable<PlatRoleUser>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && roleIds.Contains(x.RoleId))
                    .Select(x => x.UserId)
                    .ToListAsync(cancellationToken);
        }

        var tenantRoleIds = await Db.Queryable<SysRole>()
            .ForPlatform()
            .Where(x => x.TenantId == tenantId && !x.IsDeleted && (x.Name == "租户管理员" || x.Name == "管理员"))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        return tenantRoleIds.Count == 0
            ? []
            : await Db.Queryable<SysRoleUser>()
                .ForPlatform()
                .Where(x => x.TenantId == tenantId && !x.IsDeleted && tenantRoleIds.Contains(x.RoleId))
                .Select(x => x.UserId)
                .ToListAsync(cancellationToken);
    }

    /// <summary>去重（忽略大小写）并限流，顺带过滤明显不是邮箱的值。</summary>
    private static void AddAddress(List<string> addresses, string? address)
    {
        if (addresses.Count >= MaxAddresses || string.IsNullOrWhiteSpace(address))
        {
            return;
        }

        var value = address.Trim();
        if (!value.Contains('@'))
        {
            return;
        }

        if (!addresses.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            addresses.Add(value);
        }
    }
}

/// <summary>
/// 默认死信处理：所有渠道走同一套「发邮件给管理员」逻辑。
/// </summary>
/// <remarks>
/// 某个渠道要特殊处理时**不要改这里**：另写一个继承 <see cref="MessageDeadLetterHandlerBase"/>、
/// <see cref="Channel"/> 指向该渠道的处理器并注册 <see cref="IMessageDeadLetterHandler"/> 即可，
/// 本兜底实现继续负责其余渠道。
/// </remarks>
public sealed class MessageDeadLetterAdminAlertHandler(
    ISqlSugarClient db,
    IMessageChannelFactory factory,
    ILogger<MessageDeadLetterAdminAlertHandler> logger)
    : MessageDeadLetterHandlerBase(db, factory, logger)
{
    /// <inheritdoc />
    public override MessageChannelType? Channel => null;
}
