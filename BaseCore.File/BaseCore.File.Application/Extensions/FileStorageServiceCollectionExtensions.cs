using BaseCore.Files.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BaseCore.Files.Application.Extensions;

/// <summary>
/// 文件存储模块的服务登记。
/// </summary>
/// <remarks>
/// 文件存储的提供方（Local/MinIO）由 <c>FileStorageProviderResolver</c> 按 <c>FileStorage:Provider</c> 现场解析，
/// 不需要在这里登记；这里只登记"随站点启动"的 MinIO 进程托管服务。
/// <para>
/// 为什么不靠框架自动扫描：本项目走 <c>WebApplicationBuilder</c> + Furion 的 <c>builder.Inject()</c>
/// （内部是 <c>InternalApp.ConfigureApplication(IWebHostBuilder, IHostBuilder)</c> 重载），
/// 该重载不会调用 <c>AddAppHostedService</c>，因此实现 <see cref="IHostedService"/> 的类型不会被自动登记，
/// 必须显式 <c>AddHostedService</c>。
/// </para>
/// </remarks>
public static class FileStorageServiceCollectionExtensions
{
    /// <summary>
    /// 登记文件存储模块的后台服务：站点启动时读取站点根目录的 <c>minio.json</c> 并拉起 <c>minio.exe</c>。
    /// </summary>
    public static IServiceCollection AddFileStorageModule(this IServiceCollection services)
    {
        services.AddHostedService<MinioServerLauncher>();
        return services;
    }
}
