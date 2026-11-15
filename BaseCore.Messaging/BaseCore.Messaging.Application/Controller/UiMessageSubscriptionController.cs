// UiMessageSubscriptionController.cs：消息订阅接口（后台「消息中心 → 消息订阅」）：订阅规则、渠道、订阅目标与动作清单。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 消息订阅接口（后台「消息中心 → 消息订阅」）：用户订阅、角色订阅，平台管理员可按租户查看全部。
/// </summary>
[ApiDescriptionSettings("消息中心", Tag = "消息订阅", Description = "用户/角色消息订阅")]
public sealed class UiMessageSubscriptionController(IMessageSubscriptionService service) : IDynamicApiController
{
    private readonly IMessageSubscriptionService _service = service;

    /// <summary>分页查询。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageSubscriptionOutDto>> List([FromBody] SysMessageSubscriptionSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageSubscriptionSearchDto());

    /// <summary>按用户查订阅。</summary>
    [HttpPost]
    public Task<List<SysMessageSubscriptionOutDto>> ListByUser([FromBody] IdRequest input)
        => _service.ListByUserAsync(input.Id);

    /// <summary>用户列表（带订阅数）。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageSubscriberViewDto>> ListSubscribers([FromBody] SysMessageSubscriberViewSearchDto? input)
        => _service.ListSubscribersAsync(input ?? new SysMessageSubscriberViewSearchDto());

    /// <summary>新增。</summary>
    [HttpPost]
    public Task Add([FromBody] SysMessageSubscriptionSaveDto input)
        => _service.AddAsync(input);

    /// <summary>批量新增：一次给多个用户/角色订阅同一个模板，返回实际新增条数。</summary>
    [HttpPost]
    public Task<int> Adds([FromBody] MessageSubscriptionBatchAddDto input)
        => _service.AddsAsync(input);

    /// <summary>批量修改：原订阅人保留就地改，新增的人各建一条，被移除的人软删。</summary>
    [HttpPost]
    public Task<int> Upds([FromBody] MessageSubscriptionBatchUpdDto input)
        => _service.UpdsAsync(input);

    /// <summary>修改。</summary>
    [HttpPost]
    public Task Upd([FromBody] SysMessageSubscriptionSaveDto input)
        => _service.UpdAsync(input);

    /// <summary>渠道类型（后端枚举下发，界面按它动态生成开关列）。</summary>
    [HttpPost]
    public List<MessageChannelTypeDto> ChannelTypes() => _service.ChannelTypes();

    /// <summary>可订阅的按钮动作（菜单按钮权限码）。</summary>
    [HttpPost]
    public Task<List<MessageActionOptionDto>> Actions() => _service.ListActionsAsync();

    /// <summary>模板下拉（可按关键字搜索编码/名称）。</summary>
    [HttpPost]
    public Task<List<MessageTemplateOptionDto>> TemplateOptions([FromBody] MessageKeywordRequest? input)
        => _service.TemplateOptionsAsync(input?.Keyword);

    /// <summary>订阅主体下拉（用户/角色，可搜索）。</summary>
    [HttpPost]
    public Task<List<MessageSubscriberOptionDto>> SubscriberOptions([FromBody] MessageSubscriberOptionRequest? input)
        => _service.SubscriberOptionsAsync(input ?? new MessageSubscriberOptionRequest());

    /// <summary>网格里的渠道开关：单渠道开/关。</summary>
    [HttpPost]
    public Task<bool> ToggleChannel([FromBody] MessageSubscriptionChannelRequest input)
        => _service.ToggleChannelAsync(input);

    /// <summary>删除（软删）。</summary>
    [HttpPost]
    public Task Dels([FromBody] IdsRequest input)
        => _service.DelAsync(input.Ids);
}

