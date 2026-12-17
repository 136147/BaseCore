using System.Text.Encodings.Web;
using System.Text.Json;
using LogHelper;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 死信投递器：把失败消息的原文写进「本渠道」那条死信队列。
/// </summary>
/// <remarks>
/// 单独抽出来是因为两处要用：渠道消费者重试耗尽后的 <c>FallbackAsync</c>、分发消费者的 <c>FallbackAsync</c>。
/// 以前这里只改数据库状态、不投队列，RabbitMQ 管控台里一条都看不到（人工入口已在 2026-11 下线，见 readme）。
/// </remarks>
public interface IMessageDeadLetterPublisher
{
    /// <summary>把死信投递进 <paramref name="queue"/>（队列名取 <see cref="MessageQueueNames.DeadLetterOf"/>）。</summary>
    /// <remarks>投递失败只记日志、不向上抛：调用点都已经把业务状态写成死信，不能因为 broker 抖一下就整批失败。</remarks>
    Task PublishAsync(string queue, MessageDeadLetterPayload payload, CancellationToken cancellationToken = default);
}

/// <summary>
/// 消息模块未启用（<c>Messaging:Enabled=false</c>）时的死信投递器：只记一条警告。
/// </summary>
/// <remarks>
/// 关掉 MQ 时消息中心照样能用（CRUD、模板、订阅），死信只落「库里状态 + 本地文件日志」，
/// 不会因为拿不到 <see cref="IMessageDeadLetterPublisher"/> 而解析失败。
/// </remarks>
public sealed class DisabledMessageDeadLetterPublisher(ILogger<DisabledMessageDeadLetterPublisher> logger) : IMessageDeadLetterPublisher
{
    /// <inheritdoc />
    public Task PublishAsync(string queue, MessageDeadLetterPayload payload, CancellationToken cancellationToken = default)
    {
        logger.LogWarning(
            "[消息中心] 消息模块未启用（Messaging:Enabled=false），死信未投递到 {Queue}：日志 {LogIds}",
            queue, string.Join(',', payload.LogIds));
        return Task.CompletedTask;
    }
}

/// <summary>
/// 死信投递器（单例，随宿主启停）：只负责「把死信发进本渠道那条队列」，不声明队列、不消费队列。
/// </summary>
/// <remarks>
/// <para><b>队列的声明与消费都归 Maomi.MQ</b>（2026-11-15 起）：7 条死信队列各有一个
/// <see cref="MessageDeadLetterConsumerBase"/> 子类挂着 <c>[Consumer]</c>，启动即由 Maomi.MQ 声明
/// （<c>durable=true / exclusive=false / autoDelete=false</c>）并常驻消费。
/// 本类<b>不再</b> <c>QueueDeclare</c>——两个声明者只要有一处参数不一致（哪怕只是 <c>arguments</c> 传 null 还是空表），
/// 就会踩 <c>406 PRECONDITION_FAILED</c> 并关闭信道；声明只留一处，口径不会漂。</para>
/// <para><b>投递失败不拖垮业务</b>：投递时若连接已断，<see cref="PublishAsync"/> 会重连一次再发，仍失败就记日志；
/// broker 没起来时 <c>ExecuteAsync</c> 后台按 5s→10s→…→60s 退避重试预热连接。</para>
/// <para><b>投递方式</b>：默认交换机（exchange 名称为空字符串）+ routingKey = 队列名，
/// 不依赖任何 binding；消息体就是 <see cref="MessageDeadLetterPayload"/> 的 JSON（中文不转义），
/// 运维点开队列里的消息能直接读懂租户、日志 ID 与失败原因。</para>
/// </remarks>
public sealed class MessageDeadLetterPublisher : BackgroundService, IMessageDeadLetterPublisher
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly MessagingOptions _options;
    private readonly ILogger<MessageDeadLetterPublisher> _logger;

    /// <summary>重连的串行化门：多个消费者同时投递时只建一条连接。</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IConnection? _connection;
    private IChannel? _channel;

    /// <summary>构造。</summary>
    public MessageDeadLetterPublisher(MessagingOptions options, ILogger<MessageDeadLetterPublisher> logger)
    {
        _options = options;
        _logger = logger;
    }

    /// <summary>启动时预热一次连接；broker 未就绪时后台退避重试。</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(5);
        for (var attempt = 1; !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await EnsureReadyAsync(stoppingToken);
                _logger.LogInformation(
                    "[消息中心] 死信投递通道已就绪（队列由 Maomi.MQ 的死信消费者声明）：{Queues}",
                    string.Join(", ", MessageQueueNames.AllDeadLetters));
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex, "[消息中心] 连接 RabbitMQ 失败（第 {Attempt} 次），{Seconds} 秒后在后台重试",
                    attempt, (int)delay.TotalSeconds);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
        }
    }

    /// <inheritdoc />
    public async Task PublishAsync(string queue, MessageDeadLetterPayload payload, CancellationToken cancellationToken = default)
    {
        try
        {
            var channel = await EnsureReadyAsync(cancellationToken);
            var body = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
            var properties = new BasicProperties
            {
                ContentType = "application/json",
                ContentEncoding = "utf-8",
                DeliveryMode = DeliveryModes.Persistent,
                AppId = _options.AppName,
                MessageId = payload.LogIds.Count == 1 ? payload.LogIds[0].ToString() : null,
                Timestamp = new AmqpTimestamp(DateTimeOffset.Now.ToUnixTimeSeconds())
            };

            // 死信队列名过名字空间（与消费者注册时的前缀一致），否则会投到别的部署那条队列上。
            var deadLetterQueue = MqNaming.Name(queue);

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: deadLetterQueue,
                mandatory: true,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            _logger.LogWarning(
                "[消息中心] 已转入死信队列 {Queue}：日志 {LogIds}，原因 {Error}",
                queue, string.Join(',', payload.LogIds), payload.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[消息中心] 死信投递失败，死信只留在数据库里：{Queue} / 日志 {LogIds}", queue, string.Join(',', payload.LogIds));
            LogSaveHelper.LogSaveError(ex, $"[降级] 消息中心死信投递失败（queue={queue}，logs={string.Join(',', payload.LogIds)}，error={payload.Error}）");
        }
    }

    /// <summary>取一个已打开的信道；断了就重连。</summary>
    private async Task<IChannel> EnsureReadyAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_channel is null || !_channel.IsOpen)
            {
                if (_connection is null || !_connection.IsOpen)
                {
                    _connection = await CreateConnectionAsync(cancellationToken);
                }

                _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
            }

            return _channel;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            VirtualHost = string.IsNullOrWhiteSpace(_options.VirtualHost) ? "/" : _options.VirtualHost,
            AutomaticRecoveryEnabled = true
        };

        return await factory.CreateConnectionAsync($"{_options.AppName}-dead-letter", cancellationToken);
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        base.Dispose();
        try
        {
            _channel?.Dispose();
            _connection?.Dispose();
        }
        catch
        {
            // 关连接失败无所谓：宿主已经在退出了。
        }

        _gate.Dispose();
    }
}
