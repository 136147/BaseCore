namespace BaseCore.Messaging.Domain;

/// <summary>
/// 消息模块配置（appsettings 的 <c>Messaging</c> 节）。
/// </summary>
/// <remarks>
/// <para><b>默认关闭</b>：<see cref="Enabled"/> 为 false 时不注册任何 MQ 组件，
/// 没有装 RabbitMQ 的宿主（开发机、只跑接口的单元测试）不会因为连不上 broker 而启动失败。</para>
/// <para>打开后在 <c>Program.cs</c> 调 <c>builder.Services.AddBaseCoreMessaging()</c>，
/// 会注册 Maomi.MQ（RabbitMQ）、发件箱派发后台服务、消费幂等屏障与演示消费者。</para>
/// </remarks>
public sealed class MessagingOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Messaging";

    /// <summary>是否启用消息模块（默认 false）。</summary>
    public bool Enabled { get; set; }

    /// <summary>应用名（写入消息头 AppId，便于在 RabbitMQ 管理台分辨来源）。</summary>
    public string AppName { get; set; } = "BaseCore";

    /// <summary>
    /// 队列/交换机名字空间（多套部署共用同一个 RabbitMQ 时用来隔离）。
    /// </summary>
    /// <remarks>
    /// <para>为空时依次回落：顶层 <c>AppCode</c> → <see cref="AppName"/>；全为空则不加前缀（与老部署的队列名完全一致）。</para>
    /// <para>生效形式：本部署所有队列、交换机、路由键统一变成 <c>{名字空间}.原名</c>，例如
    /// <c>basecore.log</c> → <c>BaseCoreDemo.basecore.log</c>。两套部署只要这个值不同，就不会抢同一条队列。</para>
    /// <para><b>租户不进名字空间</b>：一套部署服务全部租户，消费者是共享的，租户已在消息载荷的 TenantId 里；
    /// 把租户塞进队列名只会让消费者按租户翻倍，并不会多隔离出什么。</para>
    /// </remarks>
    public string Namespace { get; set; } = string.Empty;

    /// <summary>工作节点编号（Maomi.MQ 用于区分多实例；同一应用各实例给不同值）。</summary>
    public int WorkId { get; set; } = 1;

    /// <summary>RabbitMQ 主机（默认本机）。</summary>
    public string HostName { get; set; } = "127.0.0.1";

    /// <summary>RabbitMQ AMQP 端口（默认 5672）。</summary>
    public int Port { get; set; } = 5672;

    /// <summary>RabbitMQ 账号。</summary>
    public string UserName { get; set; } = "guest";

    /// <summary>RabbitMQ 密码。</summary>
    public string Password { get; set; } = "guest";

    /// <summary>虚拟主机（默认 <c>/</c>）。</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>是否在启动时自动声明队列（默认 true；生产环境若由运维统一声明可关掉）。</summary>
    public bool AutoQueueDeclare { get; set; } = true;

    /// <summary>发件箱派发器设置。</summary>
    public OutboxDispatcherOptions Dispatcher { get; set; } = new();

    /// <summary>演示消费者设置。</summary>
    public DemoConsumerOptions Demo { get; set; } = new();
}

/// <summary>发件箱派发器设置。</summary>
public sealed class OutboxDispatcherOptions
{
    /// <summary>扫描间隔（秒）；≤0 表示不启动派发后台服务（只写发件箱，由外部程序投递）。</summary>
    public int IntervalSeconds { get; set; } = 5;

    /// <summary>单批最多取多少条。</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>最大重试次数，超过后置为失败（状态 3），不再自动重试。</summary>
    public int MaxRetry { get; set; } = 10;

    /// <summary>首次重试等待秒数（指数退避基数）。</summary>
    public int BaseDelaySeconds { get; set; } = 5;

    /// <summary>退避上限（秒）。</summary>
    public int MaxDelaySeconds { get; set; } = 300;
}

/// <summary>演示消费者设置：队列名固定写在 <see cref="MqDemoConsumer"/> 的 [Consumer] 特性上，这里只控制是否启用模拟耗时。</summary>
public sealed class DemoConsumerOptions
{
    /// <summary>模拟业务耗时（毫秒），用于观察 Qos 限流；0 表示不等待。</summary>
    public int SimulateWorkMilliseconds { get; set; }
}
