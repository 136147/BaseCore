using Maomi.MQ;
using Maomi.MQ.Consumer;
using Maomi.MQ.Filters;
using Maomi.MQ.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using BaseCore.Core.Logging.SystemLog;
using BaseCore.Core.Ex;
using BaseCore.Messaging.Domain;

namespace BaseCore.Messaging;

/// <summary>
/// 消息模块装配入口：注册 Maomi.MQ（RabbitMQ）、发件箱写入/派发、消费幂等屏障、运维控制器权限码。
/// </summary>
/// <remarks>
/// <para>宿主通常<b>不用</b>调这个方法：基础框架的 <c>AddCustomInit()</c> / <c>AddBaseCore()</c> 会通过
/// <see cref="MessagingModule"/>（<c>IBaseCoreModule</c>）自动装配本模块，所以消息中心的页面接口
/// 不会因为宿主漏写一行而炸成 “Unable to resolve service for type 'IMessageInboxService'”。</para>
/// <para>保留公开入口是为了「只想装消息模块」或代码级覆盖配置（<paramref name="configure"/>）的场景；
/// 它与自动装配共用同一个幂等标记，重复调用只生效一次。</para>
/// <para>配置节 <c>Messaging</c>：<c>Enabled=false</c>（默认）时只登记消息中心服务、不连 RabbitMQ，
/// 没装 RabbitMQ 的环境照样能启动；打开后连接失败会在后台重连并打日志，不会拖垮 HTTP 服务。</para>
/// </remarks>
public static class MessagingServiceCollectionExtensions
{
    /// <summary>注册消息模块。</summary>
    /// <param name="builder">宿主构建器。</param>
    /// <param name="configure">可选：代码里覆盖配置（优先级高于 appsettings）。</param>
    public static WebApplicationBuilder AddBaseCoreMessaging(this WebApplicationBuilder builder, Action<MessagingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // 幂等：框架自动装配（MessagingModule）与宿主显式调用可能同时发生，只生效一次，
        // 否则 OutboxDispatcher / MessageDeadLetterPublisher 等后台服务会被注册两遍、跑两份。
        if (builder.Services.IsBaseCoreModuleRegistered(MessagingModule.ModuleName))
        {
            return builder;
        }

        builder.Services.MarkBaseCoreModuleRegistered(MessagingModule.ModuleName);

        var options = new MessagingOptions();
        builder.Configuration.GetSection(MessagingOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        // 多套部署共用同一个 RabbitMQ 时必须隔离（详见 MqNaming 的注释）：
        // 优先级是 Messaging:Namespace → 顶层 AppCode（共用 Redis 时本来就要求每套部署不同）→ Messaging:AppName。
        var appCode = builder.Configuration["AppCode"];
        var namespacePrefix = !string.IsNullOrWhiteSpace(options.Namespace)
            ? options.Namespace
            : string.IsNullOrWhiteSpace(appCode) ? options.AppName : appCode;
        MqNaming.Initialize(namespacePrefix);

        // 关闭 MQ 的部署也要给出提示：没有名字空间时两套部署共用 broker 会互相抢队列。
        Console.WriteLine($"[BaseCore] 消息队列名字空间：{MqNaming.Prefix}（空 = 不加前缀；队列/交换机/路由键都将带上它）");

        // 消息中心的 CRUD/查询服务不依赖 RabbitMQ，无论 Enabled 与否都要注册：
        // 关掉 MQ 时后台页面仍要能维护模板/订阅/渠道配置、看历史发送日志，发送入口换成「明确报错」的占位实现。
        builder.Services.AddBaseCoreMessageCenter(options.Enabled);

        if (!options.Enabled)
        {
            // 关掉 MQ 也要能解析 IOutboxPublisher：消息中心的日志服务、发送服务都强依赖它，
            // 不注册会在 Build() 的容器校验阶段直接抛「Unable to resolve service」把宿主打死。
            // 占位实现只在真的往队列投递时抛友好错误，读取/维护类接口照常可用。
            builder.Services.AddScoped<IOutboxPublisher, DisabledOutboxPublisher>();
            Console.WriteLine("[BaseCore] 消息模块未启用（Messaging:Enabled=false），跳过 RabbitMQ 注册（发件箱为占位实现，投递会明确报错）。");
            return builder;
        }

        builder.Services.AddSingleton(options);

        // Maomi.MQ：扫描本模块程序集里的 [Consumer] 类型（演示消费者在这里被注册）。
        // 显式传入类型过滤器（而不是用框架默认的两个）是为了挂一个消费者拦截器：
        // 在队列声明/消费启动之前把队列名、绑定交换机、路由键、死信一起加上名字空间前缀，
        // 这样同机的另一套部署不会和本部署抢同一条队列（原因见 MqNaming）。
        builder.Services.AddMaomiMQ(
            mq =>
            {
                mq.AppName = options.AppName;
                mq.WorkId = options.WorkId;
                mq.AutoQueueDeclare = options.AutoQueueDeclare;
                mq.Rabbit = factory =>
                {
                    factory.HostName = options.HostName;
                    factory.Port = options.Port;
                    factory.UserName = options.UserName;
                    factory.Password = options.Password;
                    factory.VirtualHost = options.VirtualHost;
                };
            },
            new[] { typeof(MqDemoConsumer).Assembly },
            new ITypeFilter[] { new ConsumerTypeFilter(ApplyNamespace), new EventBusTypeFilter() });

        // 发件箱（写 + 派发）与消费幂等屏障。
        builder.Services.AddScoped<IOutboxPublisher, OutboxPublisher>();
        builder.Services.AddScoped<MqInboxGuard>();
        builder.Services.AddScoped<IMqOutboxService, MqOutboxService>();
        builder.Services.AddHostedService<OutboxDispatcher>();

        // 死信队列（每渠道一条）：投递器只负责「发进队列」，是单例服务 + 预热连接的后台服务。
        // 队列的声明与消费都交给 Maomi.MQ：每个死信队列有一个 [Consumer] 子类（MessageDeadLetterConsumerBase），
        // 启动即声明（durable、非自动删除）并常驻消费，取到就交给 IMessageDeadLetterHandler
        // （默认给平台/租户管理员发告警邮件），渠道要特殊处理时只加一个处理器实现。
        // 2026-11-15 之前这里是 BasicGet 轮询（MessageDeadLetterProcessor）：官方不推荐 pull、多副本各自空转、
        // ACK 前崩溃还会重投，已删。
        builder.Services.AddSingleton<MessageDeadLetterPublisher>();
        builder.Services.AddSingleton<IMessageDeadLetterPublisher>(sp => sp.GetRequiredService<MessageDeadLetterPublisher>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MessageDeadLetterPublisher>());

        // 系统日志改走队列：把 Core 里默认的「直写库」换成「发件箱 + basecore.log 队列」。
        // 投递失败时 MqLogWriter 内部会回落 DirectDbLogWriter，所以这里要把直写实现也登记为可解析服务。
        // 用 RemoveAll 而不是 Replace：宿主可能先注册了别的实现（例如消费方自定义的日志通道）。
        builder.Services.AddSingleton<DirectDbLogWriter>();
        builder.Services.RemoveAll<ISystemLogWriter>();
        builder.Services.AddSingleton<ISystemLogWriter, MqLogWriter>();

        // 定时任务执行日志同样改走队列：basecore.job.log（消费者 MqJobLogConsumer 异步写 SYS_JOB_LOG）。
        // 调度侧只负责把一次执行结果回传给 UiJobReport.Report，不再关心明细行怎么落库；
        // 入队失败时 MqJobLogWriter 会回落 DirectDbJobLogWriter → 文件日志。
        builder.Services.AddSingleton<DirectDbJobLogWriter>();
        builder.Services.RemoveAll<IJobLogWriter>();
        builder.Services.AddSingleton<IJobLogWriter, MqJobLogWriter>();

        // 运维接口的自定义动作：Stats/Retry/Purge/EnqueueDemo 不在 list/add/upd/del 动词表里，
        // 不登记就是「不校验权限」（fail-open），这里显式挂上权限码。
        RegisterPermissionCodes();

        Console.WriteLine($"[BaseCore] 消息模块已启用：RabbitMQ {options.HostName}:{options.Port}{options.VirtualHost}，应用 {options.AppName}（WorkId={options.WorkId}）");
        return builder;
    }

    /// <summary>
    /// 消费者拦截器：把队列、绑定交换机、路由键、死信配置统一加上名字空间前缀。
    /// </summary>
    /// <remarks>
    /// <para>必须在「声明队列/启动消费」之前改，不能事后改队列参数：队列的 <c>x-*</c> 参数在首次声明时就固定，
    /// 事后补会 <c>PRECONDITION_FAILED</c> 并且消费端起不来；换一个队列名则没有任何副作用。</para>
    /// <para>死信交换机的空字符串是「RabbitMQ 默认交换机」，要原样保留；
    /// 死信路由键默认等于死信队列名，所以两者一起改才不会投错地方。</para>
    /// </remarks>
    private static (bool Register, IConsumerOptions Options) ApplyNamespace(IConsumerOptions consumerOptions, Type consumerType)
    {
        var option = new ConsumerOptions();
        option.CopyFrom(consumerOptions);

        option.Queue = MqNaming.Name(option.Queue);
        option.BindExchange = string.IsNullOrEmpty(option.BindExchange) ? option.BindExchange : MqNaming.Exchange(option.BindExchange);
        option.RoutingKey = string.IsNullOrEmpty(option.RoutingKey) ? option.RoutingKey : MqNaming.RoutingKey(option.RoutingKey);
        option.DeadExchange = string.IsNullOrEmpty(option.DeadExchange) ? option.DeadExchange : MqNaming.Exchange(option.DeadExchange);
        option.DeadRoutingKey = string.IsNullOrEmpty(option.DeadRoutingKey) ? option.DeadRoutingKey : MqNaming.RoutingKey(option.DeadRoutingKey);

        return (true, option);
    }

    /// <summary>
    /// 登记本模块控制器动作的权限码（幂等）。
    /// </summary>
    /// <remarks>
    /// 单独暴露给 <c>BaseCore.SelfTest</c> 的「权限码覆盖率」用例：自检进程没有宿主，
    /// 不会走 <see cref="AddBaseCoreMessaging"/>，但同样需要知道这些动作在运行期是有码的。
    /// </remarks>
    public static void RegisterPermissionCodes()
    {
        PermissionMapRegistry.Register("MqOutbox.Stats", "mq_outbox:list");
        PermissionMapRegistry.Register("MqOutbox.Retry", "mq_outbox:retry");
        PermissionMapRegistry.Register("MqOutbox.Purge", "mq_outbox:del");
        PermissionMapRegistry.Register("MqOutbox.EnqueueDemo", "mq_outbox:add");
    }
}
