// UiMessageChannelController.cs：消息渠道配置接口（后台「消息中心 → 渠道配置」）。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 渠道配置接口：平台配置（<c>scope=platform</c>，PLATFORM 兜底行）与租户配置（本租户覆盖行）。
/// </summary>
[ApiDescriptionSettings("消息中心", Tag = "渠道配置", Description = "站内/企微/飞书/钉钉/短信/邮件渠道配置")]
public sealed class UiMessageChannelController(IMessageChannelConfigService service) : IDynamicApiController
{
    private readonly IMessageChannelConfigService _service = service;

    /// <summary>读取某个作用域下的渠道配置（列表语义，动作名对齐 List → ui_message_channel:list）。</summary>
    [HttpPost]
    public Task<List<SysMessageChannelOutDto>> List([FromBody] SysMessageChannelLoadRequest? input)
        => _service.LoadAsync(input?.Scope);

    /// <summary>保存渠道配置。</summary>
    [HttpPost]
    public Task Save([FromBody] SysMessageChannelSaveDto input)
        => _service.SaveAsync(input);
}

