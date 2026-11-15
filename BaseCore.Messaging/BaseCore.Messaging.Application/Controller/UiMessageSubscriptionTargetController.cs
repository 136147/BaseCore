// UiMessageSubscriptionTargetController.cs：订阅目标清单接口（订阅编辑页的目标下拉）。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 消息订阅的订阅人/角色（子表，只读）：给「消息订阅」主从页面的下半部分用。
/// </summary>
/// <remarks>只读：订阅人的增删由 <c>UiMessageSubscription/Adds|Upds</c> 整体维护，这里不提供写接口。</remarks>
[ApiDescriptionSettings("消息中心", Tag = "订阅人", Description = "消息订阅的订阅人/角色（只读子表）")]
public sealed class UiMessageSubscriptionTargetController(IMessageSubscriptionTargetService service) : IDynamicApiController
{
    private readonly IMessageSubscriptionTargetService _service = service;

    /// <summary>分页查询（按订阅 ID 过滤）。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageSubscriptionTargetOutDto>> List([FromBody] SysMessageSubscriptionTargetSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageSubscriptionTargetSearchDto());

    /// <summary>某条订阅的全部订阅人/角色。</summary>
    [HttpPost]
    public Task<List<SysMessageSubscriptionTargetOutDto>> All([FromBody] IdRequest input)
        => _service.AllAsync(input.Id);
}

