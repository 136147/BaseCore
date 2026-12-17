using System.Text.Json;
using StackExchange.Redis;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 跨实例（多服务/多副本）的 Socket 指令。Redis 频道里传的就是它的 JSON。
/// </summary>
/// <remarks>
/// 单实例时这套机制退化成「发出去自己又收到、按 Source 忽略」，不影响原有行为；
/// 多实例时 A 发出的踢人指令，B/C 收到后各自把<b>自己进程里</b>的连接踢掉，
/// 解决「用户在 A 上登录、旧页面却连在 B 的开发机上，A 的进程内登记表根本看不到那条连接」的问题。
/// </remarks>
public sealed class InternalSocketCommand
{
    /// <summary>指令类型（常量见 <see cref="InternalSocketCommandKind"/>）</summary>
    public string Kind { get; set; } = InternalSocketCommandKind.KickUser;

    /// <summary>发送方实例标识：收到自己发的指令就跳过，避免本地重复推送</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>租户编码（kickUser / broadcast / sendToUser 用）</summary>
    public string? TenantId { get; set; }

    /// <summary>用户 ID（kickUser / sendToUser 用）</summary>
    public decimal? UserId { get; set; }

    /// <summary>界面会话 ID（kickSession 用）</summary>
    public string? SessionId { get; set; }

    /// <summary>要保留的连接 ID（同一次登录里「刚连上那条」不踢）</summary>
    public string? KeepConnectionId { get; set; }

    /// <summary>要保留的界面会话 ID（新登录刚建立的那份会话不踢）</summary>
    public string? KeepSessionId { get; set; }

    /// <summary>踢下线原因（前端遮罩上显示的文案）</summary>
    public string? Reason { get; set; }

    /// <summary>业务消息（broadcast / sendToUser 用）</summary>
    public InternalSocketMessage? Message { get; set; }

    /// <summary>创建时间（排查乱序用）</summary>
    public DateTime Time { get; set; } = DateTime.Now;
}

/// <summary>跨实例 Socket 指令类型</summary>
public static class InternalSocketCommandKind
{
    /// <summary>踢掉某个租户下某个用户的全部连接</summary>
    public const string KickUser = "kickUser";

    /// <summary>踢掉某个界面会话的全部连接</summary>
    public const string KickSession = "kickSession";

    /// <summary>给租户下所有在线界面推业务消息</summary>
    public const string Broadcast = "broadcast";

    /// <summary>给指定用户推业务消息</summary>
    public const string SendToUser = "sendToUser";
}

/// <summary>
/// 内部 Socket 的 Redis 发布/订阅通道：把「踢人」「广播」这类指令扩散到所有服务实例。
/// </summary>
/// <remarks>
/// <para>
/// 为什么用 Redis 频道而不是自己维护实例列表：
/// 连接<see cref="IConnectionMultiplexer"/>本来就是宿主的单例（<c>AddRedis()</c> 注册），
/// 界面的会话也已经在 Redis 里，多实例部署时天然共享同一个 Redis；
/// 频道是「一对多」语义，实例扩缩容不需要改任何注册信息。
/// </para>
/// <para>
/// 没有 Redis（例如只接管理界面、不接框架）时 <c>Multiplexer</c> 为 null，
/// 发布/订阅直接返回，行为退回「只在单进程内推送」，不影响功能可用性。
/// </para>
/// </remarks>
public sealed class InternalSocketBackplane(
    IConnectionMultiplexer? Multiplexer,
    ILogger<InternalSocketBackplane> Logger)
{
    /// <summary>
    /// 频道名（所有实例用同一个频道）。
    /// <para>
    /// 2026-11：带应用前缀（<see cref="AppKeyScope"/>）。同机多个应用共用一个 Redis 时，
    /// 没有前缀的话 A 应用的 Socket 指令会被 B 应用的后台收走并投递到 B 的页面。
    /// </para>
    /// </summary>
    public static string ChannelName => AppKeyScope.Scope("BaseCore:InternalSocket");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>本实例标识（主机名 + 进程号，重启后自动变化）</summary>
    public string InstanceId { get; } = $"{Environment.MachineName}-{Environment.ProcessId}";

    /// <summary>是否具备跨实例能力（否则只有进程内推送）</summary>
    public bool Enabled => Multiplexer is not null;

    /// <summary>把指令发给所有实例（含自己：本地投递由订阅回调统一处理，避免两套逻辑分叉）</summary>
    public async Task PublishAsync(InternalSocketCommand command, CancellationToken cancellationToken = default)
    {
        if (Multiplexer is null)
        {
            return;
        }

        try
        {
            command.Source = InstanceId;
            var payload = JsonSerializer.Serialize(command, JsonOptions);
            await Multiplexer.GetSubscriber().PublishAsync(RedisChannel.Literal(ChannelName), payload);
        }
        catch (Exception ex)
        {
            // 广播失败不能影响本实例内的推送（调用方已经本地推过了），只记日志
            Logger.LogWarning(ex, "内部 Socket 广播失败（本实例内推送不受影响）：{Kind}", command.Kind);
        }
    }

    /// <summary>订阅频道，收到别的实例发来的指令就执行 <paramref name="Handler"/></summary>
    public async Task SubscribeAsync(Func<InternalSocketCommand, Task> Handler, CancellationToken cancellationToken = default)
    {
        if (Multiplexer is null)
        {
            return;
        }

        // 订阅回调是同步委托：这里显式声明委托类型，避免 lambda 被绑定到别的重载；
        // 真正的处理交给下面的异步方法，异常在方法内部吃掉，否则会把订阅打死。
        Action<RedisChannel, RedisValue> onMessage = (_, value) => OnMessage(value, Handler);
        await Multiplexer.GetSubscriber().SubscribeAsync(RedisChannel.Literal(ChannelName), onMessage);
    }

    private void OnMessage(RedisValue value, Func<InternalSocketCommand, Task> handler)
    {
        if (value.IsNullOrEmpty)
        {
            return;
        }

        InternalSocketCommand? command;
        try
        {
            command = JsonSerializer.Deserialize<InternalSocketCommand>(value.ToString(), JsonOptions);
        }
        catch (JsonException ex)
        {
            Logger.LogWarning(ex, "内部 Socket 广播内容无法解析，已忽略");
            return;
        }

        if (command is null || string.Equals(command.Source, InstanceId, StringComparison.Ordinal))
        {
            // 自己发的：本地已经投递过了
            return;
        }

        _ = DispatchAsync(command, handler);
    }

    private async Task DispatchAsync(InternalSocketCommand command, Func<InternalSocketCommand, Task> handler)
    {
        try
        {
            await handler(command);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "处理跨实例 Socket 指令失败：{Kind}", command.Kind);
        }
    }
}
