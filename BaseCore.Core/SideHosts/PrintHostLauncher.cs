using System.Diagnostics;
using System.Text;
using BaseCore.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BaseCore.PrintHost;

/// <summary>
/// 打印宿主在宿主配置里用到的键（只放启动器需要的部分，完整选项在 <c>BaseCore.PrintHost/PrintHostOptions.cs</c>）。
/// </summary>
public static class PrintHostOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "PrintHost";
}

/// <summary>
/// 「随宿主一起启动」的打印服务进程管理器。
/// </summary>
/// <remarks>
/// 发布时 PrintHost 会落到宿主的 <c>Print\</c> 子目录（见 <c>BaseCore/BaseCore.csproj</c> 的
/// <c>PublishPrintHostIntoPrintFolder</c> 目标），单机部署只要把 <c>PrintHost:Launch</c> 打开，
/// 宿主启动就拉起该子进程、宿主停止就结束它，用户只需要照看一个 Windows 服务。
///
/// 为什么不直接引用 BaseCore.PrintHost 工程：它是个 Blazor 宿主，引进来会把
/// <c>_framework/blazor.web.js</c> 这类框架静态资源与宿主自身的清单合并，构建时报
/// <c>DiscoverPrecompressedAssets</c> 的「An item with the same key has already been added」。
/// 启动器只需要「配置文件里的几个键 + 拉起 exe」，所以放在宿主工程里，靠命令行参数对接，
/// 与发布目录约定（Print\BaseCore.PrintHost.exe）解耦。
///
/// 关键点：
/// <list type="bullet">
/// <item>子进程的开关与地址用命令行参数覆盖（<c>--PrintHost:Enabled=true</c> 等），
/// 所以发布目录里的 <c>printhost.appsettings.json</c> 保持默认 false 也没关系，不需要每次发布后手改配置。</item>
/// <item>打印宿主不连库，只把 BaseCore 站点地址带过去，两边永远一致。</item>
/// <item>宿主退出时连同子进程树一起 <c>Kill(entireProcessTree: true)</c>，避免残留占着 5399 端口。</item>
/// </list>
/// </remarks>
public sealed class PrintHostLaunchService : IHostedService, IDisposable
{
    /// <summary>发布时 PrintHost 所在子目录名。</summary>
    public const string DefaultFolder = "Print";

    private const string ExecutableName = "BaseCore.PrintHost.exe";

    private readonly IConfiguration _configuration;
    private readonly ILogger<PrintHostLaunchService> _logger;
    private readonly object _logLock = new();
    private Process? _process;

    /// <summary>构造。</summary>
    public PrintHostLaunchService(IConfiguration configuration, ILogger<PrintHostLaunchService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!GetBool("Launch"))
        {
            return Task.CompletedTask;
        }

        var folder = ResolveFolder();
        var executable = Path.Combine(folder, ExecutableName);
        if (!File.Exists(executable))
        {
            _logger.LogWarning(
                "[PrintHost] 已开启 PrintHost:Launch，但没找到打印服务可执行文件：{Path}（发布 BaseCore 时会自动带上 Print 子目录）",
                executable);
            return Task.CompletedTask;
        }

        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in BuildArguments())
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => Append("host.out.log", e.Data);
            process.ErrorDataReceived += (_, e) => Append("host.err.log", e.Data);

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _process = process;

            _logger.LogInformation(
                "[PrintHost] 已随宿主启动打印服务（进程 {Pid}，目录 {Folder}），界面与接口地址：{Url}",
                process.Id,
                folder,
                GetString("PublicUrl") ?? "http://127.0.0.1:5399");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[PrintHost] 启动打印服务失败（{Folder}）", folder);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _logger.LogInformation("[PrintHost] 已结束随宿主启动的打印服务进程（{Pid}）", process.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[PrintHost] 结束打印服务进程失败（可能已自行退出）");
        }
        finally
        {
            process.Dispose();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _process?.Dispose();
        _process = null;
    }

    /// <summary>子进程参数：把宿主侧配置显式传过去，避免发布目录里的配置与宿主不一致。</summary>
    private List<string> BuildArguments()
    {
        var arguments = new List<string> { "--PrintHost:Enabled=true" };

        // 监听地址与对外地址是两回事：PublicUrl 可能带固定段（/print），Kestrel 不接受带路径的 listen url。
        // 优先用 Launch 专用的 Urls，没配就取 PublicUrl 的 scheme://host:port。
        var urls = SideHostPaths.ListenUrls(_configuration, PrintHostOptions.SectionName, SideHostPaths.PrintDefaultOrigin);
        if (!string.IsNullOrWhiteSpace(urls))
        {
            arguments.Add($"--PrintHost:Urls={urls}");
        }

        var baseCoreBaseUrl = GetString("BaseCoreBaseUrl") ?? GetString("ApiBaseUrl");
        if (!string.IsNullOrWhiteSpace(baseCoreBaseUrl))
        {
            arguments.Add($"--PrintHost:BaseCoreBaseUrl={baseCoreBaseUrl}");
        }

        // 发给浏览器的地址（独立端口/独立域名对外的逃生口）：只有显式配了才传，留空让子宿主按请求现算。
        var browserBaseUrl = GetString("BrowserBaseUrl");
        if (!string.IsNullOrWhiteSpace(browserBaseUrl))
        {
            arguments.Add($"--PrintHost:BrowserBaseUrl={browserBaseUrl}");
        }

        var jwtFile = GetString("JwtFile");
        if (!string.IsNullOrWhiteSpace(jwtFile))
        {
            arguments.Add($"--PrintHost:JwtFile={jwtFile}");
        }

        var pollSeconds = GetString("PollSeconds");
        if (!string.IsNullOrWhiteSpace(pollSeconds))
        {
            arguments.Add($"--PrintHost:PollSeconds={pollSeconds}");
        }

        return arguments;
    }

    private string ResolveFolder()
    {
        var configured = GetString("LaunchFolder");
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = DefaultFolder;
        }

        return Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured);
    }

    private string? GetString(string key)
    {
        var value = _configuration[$"{PrintHostOptions.SectionName}:{key}"];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private bool GetBool(string key)
    {
        return _configuration.GetValue<bool>($"{PrintHostOptions.SectionName}:{key}");
    }

    /// <summary>把子进程输出落到 Print\host.*.log（宿主自己的日志里只有一行「已启动」）。</summary>
    private void Append(string fileName, string? line)
    {
        if (line is null)
        {
            return;
        }

        try
        {
            var path = Path.Combine(ResolveFolder(), fileName);
            lock (_logLock)
            {
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志落盘失败不影响打印服务，忽略（子进程本身的输出会在停止时丢失）
        }
    }
}

/// <summary>「随宿主拉起打印服务」的注册入口。</summary>
public static class PrintHostLauncherExtensions
{
    /// <summary>
    /// 注册 <see cref="PrintHostLaunchService"/>：宿主启动时按 <c>PrintHost:Launch</c> 拉起 <c>Print\BaseCore.PrintHost.exe</c>。
    /// </summary>
    public static IServiceCollection AddBaseCorePrintHostLauncher(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IHostedService, PrintHostLaunchService>();
        return services;
    }
}
