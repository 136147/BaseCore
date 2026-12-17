using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;

namespace BaseCore.Core.Ex
{
    /// <summary>
    /// 基础框架里的「可选模块」装配约定。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 可选模块（消息中心 BaseCore.Messaging、文件存储 BaseCore.File 等）是随聚合包分发的独立程序集，
    /// 只有部分宿主会用到。它们以前需要宿主自己在 <c>Program.cs</c> 里写一行
    /// <c>builder.AddBaseCoreMessaging()</c>，漏写就会在运行期炸成
    /// “Unable to resolve service for type 'IMessageInboxService'”。
    /// 这属于基础框架的初始化职责，不应该由调用方承担，所以改成：
    /// <see cref="WebApplicationBuilderExtensions.AddBaseCore"/>（= 历史入口 <c>AddCustomInit()</c>）
    /// 在装配完 Core/Api/Data 之后，自动发现并调用这些模块。
    /// </para>
    /// <para>
    /// 发现方式是按程序集名约定（<see cref="WebApplicationBuilderExtensions.RegisterOptionalModules"/>），
    /// 所以 <c>BaseCore.Core</c> 保持零编译期依赖：没有引用某个模块的宿主照样能编译、能启动，
    /// 找不到程序集就静默跳过。模块的 <c>AddXxx()</c> 扩展方法里用
    /// <see cref="BaseCoreModuleExtensions.IsBaseCoreModuleRegistered"/> 做幂等，
    /// 因此宿主「显式调用 + 框架自动调用」同时存在也只生效一次（不会重复注册后台服务）。
    /// </para>
    /// </remarks>
    public interface IBaseCoreModule
    {
        /// <summary>模块唯一名（幂等标记用，建议写程序集/功能名，如 <c>BaseCore.Messaging</c>）。</summary>
        string Name { get; }

        /// <summary>登记模块所需的服务。</summary>
        /// <param name="Builder">宿主构建器。</param>
        void Configure(WebApplicationBuilder Builder);
    }

    /// <summary>
    /// 已装配模块的幂等标记：作为一个单例实例登记到 <see cref="IServiceCollection"/> 里，
    /// 让「宿主显式调用」与「框架自动装配」两条路径都能查到同一个模块是否已经装配过。
    /// </summary>
    public sealed class BaseCoreModuleMarker
    {
        /// <summary>构造标记。</summary>
        /// <param name="Name">模块唯一名，见 <see cref="IBaseCoreModule.Name"/>。</param>
        public BaseCoreModuleMarker(string Name) => this.Name = Name;

        /// <summary>模块唯一名。</summary>
        public string Name { get; }
    }

    /// <summary>模块幂等标记的读写扩展。</summary>
    public static class BaseCoreModuleExtensions
    {
        /// <summary>该模块是否已装配（按 <see cref="IBaseCoreModule.Name"/> 判断）。</summary>
        public static bool IsBaseCoreModuleRegistered(this IServiceCollection Services, string Name)
            => Services.Any(descriptor =>
                descriptor.ServiceType == typeof(BaseCoreModuleMarker)
                && descriptor.ImplementationInstance is BaseCoreModuleMarker marker
                && marker.Name == Name);

        /// <summary>登记模块幂等标记（重复登记自动忽略）。</summary>
        public static IServiceCollection MarkBaseCoreModuleRegistered(this IServiceCollection Services, string Name)
        {
            if (!Services.IsBaseCoreModuleRegistered(Name))
            {
                Services.AddSingleton(new BaseCoreModuleMarker(Name));
            }

            return Services;
        }
    }
}
