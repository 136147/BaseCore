namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 发件箱运维接口（<c>/api/MqOutbox/*</c>）：统计、最近消息、手动重投、联调发一条演示消息。
/// </summary>
/// <remarks>
/// <para>路由与权限码由类名推导：类名 <c>MqOutboxController</c> → <c>mq_outbox:*</c>。
/// <c>Stats</c>/<c>Retry</c>/<c>EnqueueDemo</c> 不在 <c>list/add/upd/del</c> 动词表里，
/// 已在 <c>AddBaseCoreMessaging()</c> 里用 <see cref="Core.Middle.PermissionMapRegistry"/> 显式登记，
/// 否则这类动作默认「不校验权限」。</para>
/// <para>全部动作用 POST：与仓库「控制器动作统一 POST」的约定一致（GET 仅供列表类查询的旧接口）。</para>
/// </remarks>
public sealed class MqOutboxController : IDynamicApiController
{
    private readonly IMqOutboxService _service;

    /// <summary>构造。</summary>
    public MqOutboxController(IMqOutboxService service) => _service = service;

    /// <summary>按状态统计发件箱与消费屏障数量。</summary>
    [HttpPost]
    public Task<MqOutboxStatsOutDto> Stats(CancellationToken cancellationToken = default)
        => _service.StatsAsync(cancellationToken);

    /// <summary>最近的消息（按主键倒序）。</summary>
    [HttpPost]
    public Task<List<MqOutboxOutDto>> List([FromBody] MqOutboxListInDto? input, CancellationToken cancellationToken = default)
        => _service.ListAsync(input?.Take ?? 50, cancellationToken);

    /// <summary>手动重投：把失败（3）与卡在发送中（1）的行复位为待发送。</summary>
    [HttpPost]
    public async Task<int> Retry([FromBody] MqOutboxRetryInDto? input, CancellationToken cancellationToken = default)
        => await _service.RetryAsync(input?.Ids, cancellationToken);

    /// <summary>硬删指定发件箱行及其收件箱去重行（运维清理，返回删除行数）。</summary>
    [HttpPost]
    public async Task<int> Purge([FromBody] MqOutboxPurgeInDto? input, CancellationToken cancellationToken = default)
        => await _service.PurgeAsync(input?.Ids, cancellationToken);

    /// <summary>联调：写一条演示消息进发件箱（由派发器投递到 <c>basecore.demo</c> 队列，演示消费者消费）。</summary>
    [HttpPost]
    public Task<string> EnqueueDemo([FromBody] MqDemoEnqueueInDto? input, CancellationToken cancellationToken = default)
        => _service.EnqueueDemoAsync(input ?? new MqDemoEnqueueInDto(), cancellationToken);
}
