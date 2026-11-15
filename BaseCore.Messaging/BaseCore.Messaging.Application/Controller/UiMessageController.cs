// UiMessageController.cs：站内消息接口（顶栏小铃铛）：列表、未读数、已读、批量删除（整类登记在 JwtHandler.SelfServiceActions）。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 站内消息接口（当前登录用户自己的消息 / 顶栏通知栏）。
/// </summary>
/// <remarks>
/// 整组动作都是「自服务」：只能操作自己的消息，已在 <c>JwtHandler.SelfServiceActions</c> 显式免权限码，
/// 否则普通角色没有消息中心菜单授权时顶栏都拉不出未读数。
/// </remarks>
[ApiDescriptionSettings("消息中心", Tag = "我的消息", Description = "站内消息与未读数")]
public sealed class UiMessageController(IMessageInboxService service) : IDynamicApiController
{
    private readonly IMessageInboxService _service = service;

    /// <summary>我的消息分页。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageOutDto>> List([FromBody] SysMessageSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageSearchDto());

    /// <summary>未读数。</summary>
    [HttpPost]
    public Task<int> UnreadCount()
        => _service.UnreadCountAsync();

    /// <summary>标记已读（Ids 为空 = 全部已读）。</summary>
    [HttpPost]
    public Task MarkRead([FromBody] MessageReadRequest? input)
        => _service.MarkReadAsync(input?.Ids ?? []);

    /// <summary>全部已读。</summary>
    [HttpPost]
    public Task MarkAllRead()
        => _service.MarkAllReadAsync();

    /// <summary>删除（软删）。</summary>
    [HttpPost]
    public Task Dels([FromBody] IdsRequest input)
        => _service.DelAsync(input.Ids);
}

