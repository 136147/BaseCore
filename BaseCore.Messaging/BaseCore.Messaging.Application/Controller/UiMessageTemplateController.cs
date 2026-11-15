// UiMessageTemplateController.cs：消息模板接口（后台「消息中心 → 消息模板」）。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 消息模板接口（后台「消息中心 → 消息模板」）。
/// </summary>
/// <remarks>
/// 路由与权限码由类名推导：<c>UiMessageTemplateController</c> → <c>/api/UiMessageTemplate/*</c>、<c>ui_message_template:*</c>。
/// </remarks>
[ApiDescriptionSettings("消息中心", Tag = "消息模板", Description = "消息模板与主题配置")]
public sealed class UiMessageTemplateController(IMessageTemplateService service) : IDynamicApiController
{
    private readonly IMessageTemplateService _service = service;

    /// <summary>分页查询。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageTemplateOutDto>> List([FromBody] SysMessageTemplateSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageTemplateSearchDto());

    /// <summary>详情。</summary>
    [HttpPost]
    public Task<SysMessageTemplateOutDto?> Get([FromBody] IdRequest input)
        => _service.GetAsync(input.Id);

    /// <summary>模板选项（订阅页/发送页下拉）。</summary>
    [HttpPost]
    public Task<List<SysMessageTemplateOutDto>> Options([FromBody] SysMessageTemplateSearchDto? input)
        => _service.OptionsAsync();

    /// <summary>归属租户下拉（平台页区分「平台内置 / 某个租户」的模板用）。</summary>
    [HttpPost]
    public Task<List<TenantOptionDto>> Tenants() => _service.TenantsAsync();

    /// <summary>按钮动作选项：显示「菜单 · 按钮」，值是权限码（如 sys_tenant:add）。</summary>
    [HttpPost]
    public Task<List<MessageActionOptionDto>> Actions() => _service.ActionsAsync();

    /// <summary>按钮动作所属页面的可参数字段（参数说明 / 跳转查询串从这里选）。</summary>
    [HttpPost]
    public Task<List<MessageActionFieldDto>> Fields([FromBody] MessageActionFieldsRequest? input)
        => _service.FieldsAsync(input ?? new MessageActionFieldsRequest());

    /// <summary>某条模板已绑定的按钮动作（子表，阅读用）。</summary>
    [HttpPost]
    public Task<List<SysMessageTemplateActionOutDto>> ActionsOf([FromBody] IdRequest input)
        => _service.ActionsOfAsync(input.Id);

    /// <summary>整体设置模板的按钮动作（主表缓存 ActionCode/ActionCodes 同步维护）。</summary>
    [HttpPost]
    public Task<int> SetActions([FromBody] MessageTemplateActionsRequest input)
        => _service.SetActionsAsync(input);

    /// <summary>新增。</summary>
    [HttpPost]
    public Task Add([FromBody] SysMessageTemplateSaveDto input)
        => _service.AddAsync(input);

    /// <summary>修改。</summary>
    [HttpPost]
    public Task Upd([FromBody] SysMessageTemplateSaveDto input)
        => _service.UpdAsync(input);

    /// <summary>删除（软删）。</summary>
    [HttpPost]
    public Task Dels([FromBody] IdsRequest input)
        => _service.DelAsync(input.Ids);
}

