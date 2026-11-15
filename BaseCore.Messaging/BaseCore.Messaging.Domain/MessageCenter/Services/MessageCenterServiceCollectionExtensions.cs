using BaseCore.Core.Middle;
using BaseCore.DBCore.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 消息中心的服务注册（由 <c>AddBaseCoreMessaging()</c> 调用）。
/// </summary>
public static class MessageCenterServiceCollectionExtensions
{
    /// <summary>
    /// 注册消息中心的模板/订阅/站内信/日志/渠道配置服务、渠道抽象工厂与发送入口。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="messagingEnabled">RabbitMQ 是否启用；关闭时发送入口换成「明确报错」的占位实现。</param>
    public static IServiceCollection AddBaseCoreMessageCenter(this IServiceCollection services, bool messagingEnabled)
    {
        services.AddScoped<IMessageTemplateService, MessageTemplateService>();
        services.AddScoped<IMessageSubscriptionService, MessageSubscriptionService>();
        services.AddScoped<IMessageTemplateActionService, MessageTemplateActionService>();
        services.AddScoped<IMessageSubscriptionTargetService, MessageSubscriptionTargetService>();
        services.AddScoped<IMessageInboxService, MessageInboxService>();
        services.AddScoped<IMessageLogService, MessageLogService>();
        services.AddScoped<IMessageChannelConfigService, MessageChannelConfigService>();
        services.AddScoped<MessageDispatchService>();

        if (messagingEnabled)
        {
            services.AddScoped<IMessageCenterPublisher, OutboxMessageCenterPublisher>();
        }
        else
        {
            services.AddScoped<IMessageCenterPublisher, DisabledMessageCenterPublisher>();

            // 死信投递器给渠道消费者重试耗尽时用（那时必然已启用，走到这里是「未启用 + 有人手工发了消息」这种边缘）。
            // 启用时的真实现由 AddBaseCoreMessaging 注册（单例，兼声明死信队列）；这里只兜住「未启用」这一支，
            // 否则消费者解析不到依赖。人工转死信入口 2026-11 已下线，不再有第二个使用点。
            services.AddSingleton<IMessageDeadLetterPublisher, DisabledMessageDeadLetterPublisher>();
        }

        // 渠道令牌缓存依赖 Redis；没有注册 IConnectionMultiplexer 时退化为「每次现取」。
        services.AddSingleton(sp => new MessageChannelTokenCache(
            sp.GetService<IConnectionMultiplexer>(),
            sp.GetRequiredService<ILogger<MessageChannelTokenCache>>()));

        services.AddSingleton<IMessageChannelSender, InternalMessageSender>();
        services.AddSingleton<IMessageChannelSender, WeComMessageSender>();
        services.AddSingleton<IMessageChannelSender, FeishuMessageSender>();
        services.AddSingleton<IMessageChannelSender, DingTalkMessageSender>();
        services.AddSingleton<IMessageChannelSender, SmsMessageSender>();
        services.AddSingleton<IMessageChannelSender, EmailMessageSender>();
        services.AddSingleton<IMessageChannelFactory, MessageChannelFactory>();

        // 死信处理：默认「发邮件给管理员」。渠道要特殊处理时再注册一个 Channel 指向该渠道的实现，
        // 死信消费者（MessageDeadLetterConsumerBase 子类）会优先用它，本兜底实现继续接其余渠道（含分发队列的 Channel=-1）。
        // 注册成 Scoped：处理器要查 SYS_USER / SYS_ROLE 与渠道配置（Maomi.MQ 每条消息都开一个 DI scope）。
        services.AddScoped<IMessageDeadLetterHandler, MessageDeadLetterAdminAlertHandler>();

        RegisterPermissionCodes();
        return services;
    }

    /// <summary>
    /// 登记不在 list/add/upd/del 动词表里的动作（Strict 模式下不登记会被拦成 403）。
    /// </summary>
    /// <remarks>
    /// 消息中心的动作名由模块自己登记：Core 的 <c>JwtHandler.CustomActionPermissions</c> 不再认识
    /// ui_message_*/open_message_* 这些业务码。<c>BaseCore.SelfTest</c> 的覆盖率用例也会直接调这里，
    /// 所以是 public。
    /// </remarks>
    public static void RegisterPermissionCodes()
    {
        // 模板选项：能看模板列表的人就能选模板
        PermissionMapRegistry.Register("UiMessageTemplate.Options", "ui_message_template:list");
        PermissionMapRegistry.Register("UiMessageTemplate.Actions", "ui_message_template:list");
        PermissionMapRegistry.Register("UiMessageTemplate.Fields", "ui_message_template:list");
        // 模板的按钮动作子表：读按 list，整体设置按 upd
        PermissionMapRegistry.Register("UiMessageTemplate.ActionsOf", "ui_message_template:list");
        PermissionMapRegistry.Register("UiMessageTemplate.SetActions", "ui_message_template:upd");
        PermissionMapRegistry.Register("UiMessageTemplateAction.List", "ui_message_template:list");
        PermissionMapRegistry.Register("UiMessageTemplateAction.All", "ui_message_template:list");
        PermissionMapRegistry.Register("UiMessageSubscriptionTarget.List", "ui_message_subscription:list");
        PermissionMapRegistry.Register("UiMessageSubscriptionTarget.All", "ui_message_subscription:list");
        // 渠道配置：读取按 list、保存按 upd（与菜单按钮 ui_message_channel:list/upd 一致）
        PermissionMapRegistry.Register("UiMessageChannel.Load", "ui_message_channel:list");
        PermissionMapRegistry.Register("UiMessageChannel.Save", "ui_message_channel:upd");
        // 发送日志的重试属于「修改」类运维动作（「人工转死信」已下线：死信只由发送失败重试耗尽自动产生）
        PermissionMapRegistry.Register("UiMessageLog.Retry", "ui_message_log:upd");
        // 订阅页的自定义动作：读类按 list，渠道开关按 upd（不能改别人的订阅却没有订阅修改权）
        PermissionMapRegistry.Register("UiMessageSubscription.ChannelTypes", "ui_message_subscription:list");
        PermissionMapRegistry.Register("UiMessageSubscription.Actions", "ui_message_subscription:list");
        PermissionMapRegistry.Register("UiMessageSubscription.TemplateOptions", "ui_message_subscription:list");
        PermissionMapRegistry.Register("UiMessageSubscription.SubscriberOptions", "ui_message_subscription:list");
        // 批量新增不是动词表里的 add，显式归到订阅新增权限
        PermissionMapRegistry.Register("UiMessageSubscription.Adds", "ui_message_subscription:add");
        PermissionMapRegistry.Register("UiMessageSubscription.Upds", "ui_message_subscription:upd");
        PermissionMapRegistry.Register("UiMessageSubscription.ToggleChannel", "ui_message_subscription:upd");
        // 模板的「按租户查看」是只读聚合
        PermissionMapRegistry.Register("UiMessageTemplate.Tenants", "ui_message_template:list");
        // 外部发信接口（OpenMessageController）：接口令牌路径在 JwtHandler.TryAuthorizeApiTokenAsync
        // 已经放行、不走权限码校验；这两条只给登录态人工调试兜底，界面上没有对应菜单按钮。
        PermissionMapRegistry.Register("OpenMessage.Send", "open_message:send");
        PermissionMapRegistry.Register("OpenMessage.Templates", "open_message:list");
    }
}
