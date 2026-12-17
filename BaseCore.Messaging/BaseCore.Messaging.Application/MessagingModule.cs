using BaseCore.Core.Ex;
using Microsoft.AspNetCore.Builder;

namespace BaseCore.Messaging;

/// <summary>
/// 消息模块的「框架自动装配」入口。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IBaseCoreModule"/> 由基础框架在 <c>builder.AddCustomInit()</c> / <c>AddBaseCore()</c>
/// 里按程序集约定自动发现并调用，所以消费方（宿主）<b>不需要</b>再写
/// <c>builder.AddBaseCoreMessaging()</c>——消息中心的站内信 / 模板 / 订阅 / 发送日志页面
/// 依赖的服务会随宿主初始化一起就位，不会再出现
/// “Unable to resolve service for type 'BaseCore.Messaging.Domain.IMessageInboxService'”。
/// </para>
/// <para>
/// 显式调用仍然保留且是幂等的：老宿主里的 <c>builder.AddBaseCoreMessaging()</c> 与这里的自动装配
/// 只会生效一次（靠 <see cref="BaseCoreModuleExtensions.IsBaseCoreModuleRegistered"/>），
/// 不会重复注册后台服务。队列开关仍然只看配置 <c>Messaging:Enabled</c>。
/// </para>
/// </remarks>
public sealed class MessagingModule : IBaseCoreModule
{
    /// <summary>模块唯一名（幂等标记用）。</summary>
    public const string ModuleName = "BaseCore.Messaging";

    /// <inheritdoc />
    public string Name => ModuleName;

    /// <inheritdoc />
    public void Configure(WebApplicationBuilder Builder) => Builder.AddBaseCoreMessaging();
}
