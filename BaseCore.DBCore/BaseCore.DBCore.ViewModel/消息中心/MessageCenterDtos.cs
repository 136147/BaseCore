using BaseCore.DBCore.Model;
using BaseCore.DBCore.Model.Base;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>消息模板-保存 DTO</summary>
    public class SysMessageTemplateSaveDto : SysMessageTemplate
    {
    }

    /// <summary>消息模板-输出 DTO</summary>
    public class SysMessageTemplateOutDto : SysMessageTemplate
    {
        /// <summary>按钮动作显示名（菜单名 · 按钮名；多动作时是第一个动作，兼容旧列）</summary>
        public string? ActionName { get; set; }

        /// <summary>全部按钮动作显示名（多动作时顿号分隔，不落库）</summary>
        public string? ActionNames { get; set; }

        /// <summary>按钮动作数量（子表条数，不落库）</summary>
        public int ActionCount { get; set; }

        /// <summary>
        /// 归属租户名称（不落库）：平台身份看「所有租户 + 平台」的模板时，必须能一眼看出这条是谁的。
        /// 平台内置模板显示「平台」，其它显示租户名称（查不到名称时回落到租户编码）。
        /// </summary>
        public string? TenantName { get; set; }
    }

    /// <summary>消息模板按钮动作-输出 DTO（子表）</summary>
    public class SysMessageTemplateActionOutDto : SysMessageTemplateAction
    {
        /// <summary>动作显示名（菜单名 · 按钮名，不落库）</summary>
        public string? ActionName { get; set; }
    }

    /// <summary>消息模板按钮动作-查询参数（子表）</summary>
    public class SysMessageTemplateActionSearchDto : BaseSearch
    {
        /// <summary>所属模板 ID</summary>
        public decimal MstId { get; set; }
    }

    /// <summary>保存模板的按钮动作集合（整体替换）</summary>
    public class MessageTemplateActionsRequest
    {
        /// <summary>模板 ID</summary>
        public decimal TemplateId { get; set; }

        /// <summary>按钮动作权限码列表</summary>
        public List<string> ActionCodes { get; set; } = new();
    }

    /// <summary>消息模板-查询参数</summary>
    public class SysMessageTemplateSearchDto : BaseSearch
    {
        /// <summary>模板编码（模糊）</summary>
        public string? Code { get; set; }

        /// <summary>模板名称（模糊）</summary>
        public string? Name { get; set; }

        /// <summary>分组</summary>
        public string? Category { get; set; }

        /// <summary>关键字（编码/名称/动作码任意命中）</summary>
        public string? Keyword { get; set; }

        /// <summary>租户编码（平台侧跨租户查询用；空 = 不限租户，PLATFORM = 只看平台内置模板）</summary>
        public string? TenantCode { get; set; }
    }

    // 归属租户下拉项统一用 BaseCore.DBCore.ViewModel.TenantOptionDto（见「租户/TenantOptionDto.cs」），
    // 消息中心、定时任务等所有跨租户平台页共用一份，不要再在本文件里重复声明。

    /// <summary>消息订阅-保存 DTO</summary>
    public class SysMessageSubscriptionSaveDto : SysMessageSubscription
    {
    }

    /// <summary>消息订阅-批量新增 DTO（一次给多个用户/角色订阅同一个模板）</summary>
    public class MessageSubscriptionBatchAddDto
    {
        /// <summary>订阅主体类型（0 用户 / 1 角色）</summary>
        public int SubscriberType { get; set; }

        /// <summary>订阅主体 ID 列表（用户 ID 或角色 ID；一个主体一条订阅）</summary>
        public List<decimal> SubscriberIds { get; set; } = new();

        /// <summary>消息模板 ID</summary>
        public decimal TemplateId { get; set; }

        /// <summary>接收渠道位掩码</summary>
        public int ChannelMask { get; set; }

        /// <summary>备注</summary>
        public string? Remark { get; set; }

        /// <summary>是否启用</summary>
        public bool IsEnabled { get; set; } = true;
    }

    /// <summary>消息订阅-批量修改 DTO（同一条订阅可增删多个用户/角色）</summary>
    public class MessageSubscriptionBatchUpdDto : MessageSubscriptionBatchAddDto
    {
        /// <summary>要修改的订阅 ID（原订阅人保留就地改；不在列表里则软删）</summary>
        public decimal Id { get; set; }
    }

    /// <summary>消息订阅-输出 DTO</summary>
    public class SysMessageSubscriptionOutDto : SysMessageSubscription
    {
        /// <summary>订阅主体名称（旧结构兼容：单订阅人时回填，不落库）</summary>
        public string? SubscriberName { get; set; }

        /// <summary>订阅主体编码（旧结构兼容：单订阅人时回填，不落库）</summary>
        public string? SubscriberCode { get; set; }

        /// <summary>订阅主体类型文案（旧结构兼容）</summary>
        public string? SubscriberTypeText { get; set; }

        /// <summary>订阅人摘要（如「租户管理员、管理员 等 3 个」，不落库）</summary>
        public string? SubscriberSummary { get; set; }

        /// <summary>订阅人数量（子表条数，不落库）</summary>
        public int SubscriberCount { get; set; }

        /// <summary>接收渠道文案（逗号分隔）</summary>
        public string? ChannelText { get; set; }

        /// <summary>模板编码（不落库）</summary>
        public string? TemplateCode { get; set; }

        /// <summary>模板名称（不落库）</summary>
        public string? TemplateName { get; set; }

        /// <summary>按钮动作的界面名称（不落库，如「租户管理 · 新增」）</summary>
        public string? ActionName { get; set; }

        /// <summary>全部按钮动作显示名（不落库）</summary>
        public string? ActionNames { get; set; }

        // 下面六个是「每个渠道一列开关」的网格扩展列：
        // 值由 ChannelMask 展开，前端不需要自己算位运算；改开关走 ToggleChannel 接口。
        /// <summary>是否发站内信</summary>
        public bool ChannelInternal { get; set; }

        /// <summary>是否发企业微信</summary>
        public bool ChannelWeCom { get; set; }

        /// <summary>是否发飞书</summary>
        public bool ChannelFeishu { get; set; }

        /// <summary>是否发钉钉</summary>
        public bool ChannelDingTalk { get; set; }

        /// <summary>是否发短信</summary>
        public bool ChannelSms { get; set; }

        /// <summary>是否发邮件</summary>
        public bool ChannelEmail { get; set; }

        /// <summary>
        /// 归属租户名称（不落库）：平台身份看「所有租户」的订阅时用来区分行属于谁，
        /// 平台行显示「平台」，查不到名称时回落到租户编码。
        /// </summary>
        public string? TenantName { get; set; }
    }

    /// <summary>消息订阅的订阅人/角色-输出 DTO（子表）</summary>
    public class SysMessageSubscriptionTargetOutDto : SysMessageSubscriptionTarget
    {
        /// <summary>订阅主体名称（用户昵称 / 角色名称，不落库）</summary>
        public string? SubscriberName { get; set; }

        /// <summary>订阅主体编码（用户编号 / 角色编码，不落库）</summary>
        public string? SubscriberCode { get; set; }

        /// <summary>订阅主体类型文案（用户 / 角色）</summary>
        public string? SubscriberTypeText { get; set; }
    }

    /// <summary>订阅人子表-查询参数</summary>
    public class SysMessageSubscriptionTargetSearchDto : BaseSearch
    {
        /// <summary>所属订阅 ID</summary>
        public decimal MstId { get; set; }
    }

    /// <summary>订阅渠道类型（后端枚举下发给界面，前端按它动态生成开关列）</summary>
    public class MessageChannelTypeDto
    {
        /// <summary>渠道枚举值（0 站内 / 1 企业微信 / 2 飞书 / 3 钉钉 / 4 短信 / 5 邮件）</summary>
        public int Channel { get; set; }

        /// <summary>渠道名称</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>位值（1 &lt;&lt; channel），ChannelMask 就是这些位的并集</summary>
        public int Bit { get; set; }
    }

    /// <summary>订阅可选的动作（菜单按钮权限码）</summary>
    public class MessageActionOptionDto
    {
        /// <summary>动作编码（权限码，如 plat_tenant:add）</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>界面名称（如「租户管理 · 新增」）</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>所属菜单名称</summary>
        public string? MenuName { get; set; }

        /// <summary>所属页面（页签）编码</summary>
        public string? PageCode { get; set; }

        /// <summary>所属页面（页签）名称</summary>
        public string? PageName { get; set; }

        /// <summary>所属页面路径（如 /admin/plat/tenant），消息模板的「跳转路径」从这里选</summary>
        public string? PagePath { get; set; }
    }

    /// <summary>模板「参数说明 / 跳转查询串」可选的字段（来自动作所属页面的列设置）</summary>
    public class MessageActionFieldDto
    {
        /// <summary>字段名（如 code、name）</summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>字段显示名（列设置里配的标题，没配就用字段名）</summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>按按钮动作取页面字段的入参</summary>
    public class MessageActionFieldsRequest
    {
        /// <summary>已选按钮动作的权限码（取第一个能对上页面列设置的动作）</summary>
        public List<string>? ActionCodes { get; set; }
    }

    /// <summary>模板下拉选项</summary>
    public class MessageTemplateOptionDto
    {
        /// <summary>模板 ID</summary>
        public decimal Id { get; set; }

        /// <summary>模板编码</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>模板名称</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>绑定按钮动作（空 = 只能按模板编码手动发送）</summary>
        public string? ActionCode { get; set; }

        /// <summary>按钮动作显示名（「菜单 · 按钮」）</summary>
        public string? ActionName { get; set; }
    }

    /// <summary>订阅主体下拉选项（用户或角色）</summary>
    public class MessageSubscriberOptionDto
    {
        /// <summary>主体 ID（用户 ID / 角色 ID）</summary>
        public decimal Id { get; set; }

        /// <summary>显示名</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>账号 / 角色编码（搜索用）</summary>
        public string? Code { get; set; }
    }

    /// <summary>订阅主体下拉请求</summary>
    public class MessageSubscriberOptionRequest
    {
        /// <summary>0 用户 / 1 角色</summary>
        public int SubscriberType { get; set; }

        /// <summary>关键字（账号/昵称/角色名）</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>通用关键字请求（下拉搜索用）</summary>
    public class MessageKeywordRequest
    {
        /// <summary>关键字</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>订阅渠道开关请求（网格里的开关列直接调）</summary>
    public class MessageSubscriptionChannelRequest
    {
        /// <summary>订阅 ID</summary>
        public decimal Id { get; set; }

        /// <summary>渠道枚举值</summary>
        public int Channel { get; set; }

        /// <summary>true 打开 / false 关闭</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>消息订阅-查询参数</summary>
    public class SysMessageSubscriptionSearchDto : BaseSearch
    {
        /// <summary>主体类型（0 用户 / 1 角色；null = 全部）</summary>
        public int? SubscriberType { get; set; }

        /// <summary>主体 ID</summary>
        public decimal? SubscriberId { get; set; }

        /// <summary>关键字（模板/动作码/主体名称/备注）</summary>
        public string? Keyword { get; set; }

        /// <summary>租户编码（平台侧跨租户查询用）</summary>
        public string? TenantCode { get; set; }
    }

    /// <summary>站内消息-输出 DTO</summary>
    public class SysMessageOutDto : SysMessage
    {
        /// <summary>已读状态文案</summary>
        public string? IsReadText { get; set; }
    }

    /// <summary>站内消息-查询参数</summary>
    public class SysMessageSearchDto : BaseSearch
    {
        /// <summary>只看未读 / 已读（null = 全部）</summary>
        public bool? IsRead { get; set; }

        /// <summary>关键字（标题/正文）</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>消息发送日志-输出 DTO</summary>
    public class SysMessageLogOutDto : SysMessageLog
    {
        /// <summary>状态文案</summary>
        public string? StatusText { get; set; }

        /// <summary>渠道文案</summary>
        public string? ChannelText { get; set; }

        /// <summary>
        /// 归属租户名称（不落库）：平台身份看「所有租户」的发送日志时用来区分行属于谁，
        /// 平台行显示「平台」，查不到名称时回落到租户编码。
        /// </summary>
        public string? TenantName { get; set; }

        /// <summary>
        /// 模板编号（不落库）：日志表只存 <see cref="SysMessageLog.TemplateId"/>，
        /// 列表按它回查 SYS_MESSAGE_TEMPLATE 的 Code，比主题编码更能定位是哪条模板发的。
        /// </summary>
        public string? TemplateCode { get; set; }

        /// <summary>
        /// 模板名称（不落库）：同上，回查模板的 Name；模板已删或没走模板时回落到 <c>#&lt;TemplateId&gt;</c>。
        /// </summary>
        public string? TemplateName { get; set; }
    }

    /// <summary>消息发送日志-查询参数</summary>
    public class SysMessageLogSearchDto : BaseSearch
    {
        /// <summary>发送状态（null = 全部）</summary>
        public int? Status { get; set; }

        /// <summary>渠道（null = 全部）</summary>
        public int? Channel { get; set; }

        /// <summary>收件人 ID</summary>
        public decimal? ReceiverId { get; set; }

        /// <summary>关键字（收件人/模板编号/模板名称/失败原因）</summary>
        public string? Keyword { get; set; }

        /// <summary>租户编码（平台侧跨租户查询用）</summary>
        public string? TenantCode { get; set; }
    }

    /// <summary>消息渠道配置-保存 DTO</summary>
    public class SysMessageChannelSaveDto : SysMessageChannel
    {
        /// <summary>作用域：tenant（默认）/ platform</summary>
        public string? Scope { get; set; }
    }

    /// <summary>消息渠道配置-输出 DTO</summary>
    public class SysMessageChannelOutDto : SysMessageChannel
    {
    }

    /// <summary>消息渠道配置-加载请求</summary>
    public class SysMessageChannelLoadRequest
    {
        /// <summary>作用域：tenant（默认）/ platform</summary>
        public string? Scope { get; set; }
    }

    /// <summary>
    /// 发送消息请求（内部服务 / 外部接口 / 后台测试发送共用）。
    /// </summary>
    /// <remarks>
    /// 调用方既可以直接给 <see cref="Title"/>/<see cref="Content"/>（不用模板），
    /// 也可以只给 <see cref="TemplateCode"/> 让模板 + <see cref="Params"/> 组装。
    /// 不指定用户/角色时按模板订阅解析收件人；指定了就只发给这些人（角色会自动展开成角色下的用户）。
    /// </remarks>
    public class MessageSendRequest
    {
        /// <summary>模板编码（为空时只能直接给标题/正文）</summary>
        public string? TemplateCode { get; set; }

        /// <summary>直接指定标题（不走模板时必填）</summary>
        public string? Title { get; set; }

        /// <summary>直接指定正文</summary>
        public string? Content { get; set; }

        /// <summary>模板参数（键不区分大小写，占位符写 {key}）</summary>
        public Dictionary<string, string?> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>指定用户（为空时按订阅解析）</summary>
        public List<decimal> UserIds { get; set; } = [];

        /// <summary>指定用户账号（外部接口不知道内部 ID 时用）</summary>
        public List<string> Accounts { get; set; } = [];

        /// <summary>指定角色（会展开成角色下的用户）</summary>
        public List<decimal> RoleIds { get; set; } = [];

        /// <summary>接收渠道位掩码（null = 按订阅；1 = 只发站内）</summary>
        public int? ChannelMask { get; set; }

        /// <summary>点击跳转路径（空 = 用模板的）</summary>
        public string? LinkPath { get; set; }

        /// <summary>点击跳转查询串（空 = 用模板的）</summary>
        public string? LinkQuery { get; set; }

        /// <summary>来源（菜单编码/业务编码）</summary>
        public string? Source { get; set; }

        /// <summary>租户编码（外部接口按租户发送时指定；空 = 当前登录租户）</summary>
        public string? TenantCode { get; set; }
    }

    /// <summary>发送消息结果</summary>
    public class MessageSendResultDto
    {
        /// <summary>入队后的消息 ID（排查用，对应 SYS_OUTBOX.MESSAGEID）</summary>
        public string MessageId { get; set; } = string.Empty;

        /// <summary>解析出的收件人数（异步发送，仅入队时能立刻算出来的部分）</summary>
        public int ReceiverCount { get; set; }
    }

    /// <summary>标记已读请求</summary>
    public class MessageReadRequest
    {
        /// <summary>要标记为已读的消息 ID；为空表示全部</summary>
        public List<decimal> Ids { get; set; } = [];
    }

    /// <summary>
    /// 站内消息实时推送（跨层接口）。
    /// </summary>
    /// <remarks>
    /// 实现放在 <c>BaseCore.Admin</c>（用已有的 InternalSocketNotifier 推 <c>ReceiveMessage</c>），
    /// 界面层不因消息模块反向引用框架程序集；Messaging 侧只依赖这个接口，取不到实现就退化成「只落库不实时推」。
    /// </remarks>
    public interface IMessagePushNotifier
    {
        /// <summary>把一条站内消息实时推给指定用户。</summary>
        Task PushAsync(string tenantId, decimal userId, MessagePushPayload payload);
    }

    /// <summary>站内消息推送载荷</summary>
    public class MessagePushPayload
    {
        /// <summary>站内消息 ID</summary>
        public decimal MessageId { get; set; }

        /// <summary>发送人显示名（系统发送时为「系统」）</summary>
        public string? SenderName { get; set; }

        /// <summary>标题</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>正文</summary>
        public string? Content { get; set; }

        /// <summary>点击跳转路径</summary>
        public string? LinkPath { get; set; }

        /// <summary>点击跳转查询串</summary>
        public string? LinkQuery { get; set; }

        /// <summary>未读总数（推给前端更新角标）</summary>
        public int UnreadCount { get; set; }
    }

    /// <summary>
    /// 消息中心内部发送入口：业务代码只依赖这个接口（放在 ViewModel，业务模块不必引用消息模块）。
    /// </summary>
    public interface IMessageCenterPublisher
    {
        /// <summary>
        /// 投递一条发送请求（先入队，收件人解析由消费者异步完成）。
        /// </summary>
        /// <param name="request">发送请求（模板/收件人/渠道）。</param>
        /// <param name="tenantId">租户编码；为空时依次取请求里的 <c>TenantCode</c> 与当前登录租户。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>发送结果（消息 ID 可用于排查）。</returns>
        Task<MessageSendResultDto> PublishAsync(MessageSendRequest request, string? tenantId = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按「按钮动作」发通知：业务代码只说发生了哪个动作（权限码）+ 渲染参数，
        /// 用哪个模板、发给订阅了谁、走哪些渠道全部由消息中心的配置决定。
        /// </summary>
        /// <param name="actionCode">按钮动作权限码（如 <c>plat_tenant:add</c>）。</param>
        /// <param name="parameters">模板渲染参数（键不区分大小写，占位符 <c>{key}</c>）。</param>
        /// <param name="tenantId">租户编码；为空取当前登录租户。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>发送结果（没有模板绑定该动作时入队会被跳过，返回空 MessageId）。</returns>
        Task<MessageSendResultDto> PublishActionAsync(
            string actionCode,
            IDictionary<string, string?>? parameters = null,
            string? tenantId = null,
            CancellationToken cancellationToken = default);
    }
}
