using System.Diagnostics;
using System.Text;
using BaseCore.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BaseCore.ReportHost;

/// <summary>
/// 报表服务在宿主配置里用到的键（只放启动器需要的部分，完整选项在 <c>BaseCore.ReportHost/ReportHostOptions.cs</c>）。
/// </summary>
public static class ReportHostOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "ReportHost";
}

/// <summary>
/// 「随宿主一起启动」的报表服务进程管理器。
/// </summary>
/// <remarks>
/// 发布时 ReportHost 会落到宿主的 <c>Report\</c> 子目录（见 <c>BaseCore/BaseCore.csproj</c> 的
/// <c>PublishReportHostIntoReportFolder</c> 目标），单机部署只要把 <c>ReportHost:Launch</c> 打开，
/// 宿主启动就拉起该子进程、宿主停止就结束它，用户只需要照看一个 Windows 服务。
///
/// 为什么不直接引用 BaseCore.ReportHost 工程：它有自己的 <c>wwwroot</c>（index.html/app.js/designer.js），
/// 引进来会与宿主自身的静态资源清单合并（同 PrintHost 踩过的 NETSDK1152 / DiscoverPrecompressedAssets 冲突）。
/// 启动器只需要「配置文件里的几个键 + 拉起 exe」，所以放在宿主工程里，靠命令行参数与发布目录约定对接。
/// </remarks>
public sealed class ReportHostLaunchService : IHostedService, IDisposable
{
    /// <summary>发布时 ReportHost 所在子目录名。</summary>
    public const string DefaultFolder = "Report";

    private const string ExecutableName = "BaseCore.ReportHost.exe";

    private readonly IConfiguration _configuration;
    private readonly ILogger<ReportHostLaunchService> _logger;
    private readonly object _logLock = new();
    private Process? _process;

    /// <summary>构造。</summary>
    public ReportHostLaunchService(IConfiguration configuration, ILogger<ReportHostLaunchService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!GetBool("Launch") && !GetBool("AutoStart"))
        {
            return Task.CompletedTask;
        }

        var folder = ResolveFolder();
        var executable = Path.Combine(folder, ExecutableName);
        if (!File.Exists(executable))
        {
            _logger.LogWarning(
                "[ReportHost] 已开启 ReportHost:Launch，但没找到报表服务可执行文件：{Path}（发布 BaseCore 时会自动带上 Report 子目录）",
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
                "[ReportHost] 已随宿主启动报表服务（进程 {Pid}，目录 {Folder}），界面地址：{Url}",
                process.Id,
                folder,
                GetString("PublicUrl") ?? "http://127.0.0.1:5499");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[ReportHost] 启动报表服务失败（{Folder}）", folder);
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
                _logger.LogInformation("[ReportHost] 已结束随宿主启动的报表服务进程（{Pid}）", process.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[ReportHost] 结束报表服务进程失败（可能已自行退出）");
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
        var arguments = new List<string> { "--ReportHost:Enabled=true" };

        // 监听地址与对外地址分开：PublicUrl 可能带固定段（/report），不能当 listen url 传给 Kestrel。
        var urls = SideHostPaths.ListenUrls(_configuration, ReportHostOptions.SectionName, SideHostPaths.ReportDefaultOrigin);
        if (!string.IsNullOrWhiteSpace(urls))
        {
            arguments.Add($"--ReportHost:Urls={urls}");
        }

        var baseCoreBaseUrl = GetString("BaseCoreBaseUrl") ?? GetString("ApiBaseUrl");
        if (!string.IsNullOrWhiteSpace(baseCoreBaseUrl))
        {
            arguments.Add($"--ReportHost:BaseCoreBaseUrl={baseCoreBaseUrl}");
        }

        // 发给浏览器的地址（独立端口/独立域名对外的逃生口）：只有显式配了才传，留空让子宿主按请求现算。
        var browserBaseUrl = GetString("BrowserBaseUrl");
        if (!string.IsNullOrWhiteSpace(browserBaseUrl))
        {
            arguments.Add($"--ReportHost:BrowserBaseUrl={browserBaseUrl}");
        }

        var timeoutSeconds = GetString("TimeoutSeconds");
        if (!string.IsNullOrWhiteSpace(timeoutSeconds))
        {
            arguments.Add($"--ReportHost:TimeoutSeconds={timeoutSeconds}");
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
        var value = _configuration[$"{ReportHostOptions.SectionName}:{key}"];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private bool GetBool(string key)
    {
        return _configuration.GetValue<bool>($"{ReportHostOptions.SectionName}:{key}");
    }

    /// <summary>把子进程输出落到 Report\host.*.log（宿主自己的日志里只有一行「已启动」）。</summary>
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
            // 日志落盘失败不影响报表服务，忽略（子进程本身的输出会在停止时丢失）
        }
    }
}

/// <summary>「随宿主拉起报表服务」的注册入口。</summary>
public static class ReportHostLauncherExtensions
{
    /// <summary>
    /// 注册 <see cref="ReportHostLaunchService"/>：宿主启动时按 <c>ReportHost:Launch</c> 拉起 <c>Report\BaseCore.ReportHost.exe</c>。
    /// </summary>
    public static IServiceCollection AddBaseCoreReportHostLauncher(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IHostedService, ReportHostLaunchService>();
        return services;
    }
}
