using BaseCore.Core.Ex;
using BaseCore.Files.Application.Extensions;
using Microsoft.AspNetCore.Builder;

namespace BaseCore.Files.Application;

/// <summary>
/// 文件存储模块的「框架自动装配」入口。
/// </summary>
/// <remarks>
/// <para>
/// 之前「随包 MinIO」只在 BaseCore 自己的宿主（<c>BaseCore\Program.cs</c>）里登记了
/// <see cref="AddFileStorageModule"/>，消费方（引用 BaseCore 包的其他站点）拿不到
/// <c>MinioServerLauncher</c>：产物里明明有 <c>MinIO\minio.exe</c> 与 <c>minio.json</c>，
/// 启动时却一条 <c>[MinIO]</c> 日志都没有，配置写 <c>FileStorage:Provider=Minio</c> 也连不上。
/// </para>
/// <para>
/// 这个模块让 <c>builder.AddCustomInit()</c> / <c>AddBaseCore()</c> 自动把后台服务登记进宿主，
/// 消费方不需要再写一行代码。<see cref="AddFileStorageModule"/> 本身幂等（重复调用只是多一次
/// <c>AddHostedService</c>，由 <see cref="BaseCoreModuleExtensions.IsBaseCoreModuleRegistered"/> 兜住）。
/// </para>
/// <para>
/// 是否真的拉起进程仍取决于站点根目录的 <c>minio.json</c>：文件不存在、<c>Enabled=false</c>、
/// exe 找不到、端口已被占用（<c>SkipWhenPortInUse</c>）时都只记一条日志并跳过，不会影响站点启动。
/// </para>
/// </remarks>
public sealed class FileStorageModule : IBaseCoreModule
{
    /// <summary>模块唯一名（幂等标记用）。</summary>
    public const string ModuleName = "BaseCore.FileStorage";

    /// <inheritdoc />
    public string Name => ModuleName;

    /// <inheritdoc />
    public void Configure(WebApplicationBuilder Builder) => Builder.Services.AddFileStorageModule();
}
