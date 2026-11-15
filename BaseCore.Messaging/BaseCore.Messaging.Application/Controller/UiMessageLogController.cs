// UiMessageLogController.cs：消息日志接口（后台「消息中心 → 发送日志」）：列表、人工重试。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。
// 2026-11 去掉「人工转死信」：死信只由「连续发送失败、重试次数用尽」自动产生，
// 手工标出来的死信会让告警邮件里的「失败原因：人工转入死信队列」这种非原生信息误导排查。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 消息发送日志接口（「日志管理 → 消息发送日志」）：状态、重试、异常排查。
/// </summary>
[ApiDescriptionSettings("消息中心", Tag = "发送日志", Description = "消息发送日志与重试")]
public sealed class UiMessageLogController(IMessageLogService service) : IDynamicApiController
{
    private readonly IMessageLogService _service = service;

    /// <summary>分页查询。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageLogOutDto>> List([FromBody] SysMessageLogSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageLogSearchDto());

    /// <summary>异常/死信重新入队。</summary>
    [HttpPost]
    public Task<int> Retry([FromBody] IdsRequest input)
        => _service.RetryAsync(input.Ids);
}

