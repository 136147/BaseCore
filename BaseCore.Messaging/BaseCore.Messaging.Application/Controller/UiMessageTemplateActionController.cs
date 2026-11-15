// UiMessageTemplateActionController.cs：模板动作清单接口（模板编辑页的动作下拉）。
// 自 MessageCenterControllers.cs 拆出（原 8 个控制器挤在一个 286 行文件里）：控制器路由与权限码由类名推导，类名一个都不能改。

using BaseCore.DBCore.ViewModel;

namespace BaseCore.Messaging.Application.Controller;

/// <summary>
/// 消息模板的按钮动作（子表，只读）：给「消息模板」主从页面的下半部分用。
/// </summary>
/// <remarks>只读：动作的增删由 <c>UiMessageTemplate/SetActions</c> 整体替换，这里不提供写接口。</remarks>
[ApiDescriptionSettings("消息中心", Tag = "模板按钮动作", Description = "消息模板已绑定的按钮动作（只读子表）")]
public sealed class UiMessageTemplateActionController(IMessageTemplateActionService service) : IDynamicApiController
{
    private readonly IMessageTemplateActionService _service = service;

    /// <summary>分页查询（按模板 ID 过滤）。</summary>
    [HttpPost]
    public Task<PagedRes<SysMessageTemplateActionOutDto>> List([FromBody] SysMessageTemplateActionSearchDto? input)
        => _service.ListAsync(input ?? new SysMessageTemplateActionSearchDto());

    /// <summary>某个模板的全部按钮动作。</summary>
    [HttpPost]
    public Task<List<SysMessageTemplateActionOutDto>> All([FromBody] IdRequest input)
        => _service.AllAsync(input.Id);
}

