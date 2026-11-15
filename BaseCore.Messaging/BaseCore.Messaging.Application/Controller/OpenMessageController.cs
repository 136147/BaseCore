// OpenMessageController.cs：对外开放的消息发送接口：接口令牌调用（bcak_ 前缀），给第三方系统发模板消息。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 外部接口（消息中心对外开放的部分）：用「接口令牌」调用，Scopes 至少要含 <c>OpenMessage:*</c>。
/// </summary>
/// <remarks>
/// <para>只开放消息中心的发送/模板读取，不暴露任何管理面接口；令牌由「系统管理 → 接口令牌」按需申请，
/// 范围勾「消息中心」。接口令牌走 <c>JwtHandler.TryAuthorizeApiTokenAsync</c>，不经过登录态与权限码校验。</para>
/// <para>租户由令牌所属租户决定：请求里的 <c>TenantCode</c> 只在平台令牌下才有意义，租户令牌会自动落到自己租户。</para>
/// </remarks>
[ApiDescriptionSettings("消息中心", Tag = "外部接口", Description = "消息中心对外接口（接口令牌）")]
public sealed class OpenMessageController(IMessageCenterPublisher publisher, IMessageTemplateService templates) : IDynamicApiController
{
    private readonly IMessageCenterPublisher _publisher = publisher;
    private readonly IMessageTemplateService _templates = templates;

    /// <summary>发送消息（按用户列表/账号/角色/模板订阅）。</summary>
    [HttpPost]
    public Task<MessageSendResultDto> Send([FromBody] MessageSendRequest input)
        => _publisher.PublishAsync(input);

    /// <summary>可用的消息模板。</summary>
    [HttpPost]
    public Task<List<SysMessageTemplateOutDto>> Templates([FromBody] SysMessageTemplateSearchDto? input)
        => _templates.OptionsAsync();
}

