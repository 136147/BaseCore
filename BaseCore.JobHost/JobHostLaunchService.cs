using System.Diagnostics;
using System.Text;
using BaseCore.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BaseCore.JobHost;

/// <summary>
/// 「随宿主一起启动」的调度服务进程管理器。
/// </summary>
/// <remarks>
/// 发布时 JobHost 会落到宿主的 <c>Job\</c> 子目录（见 <c>BaseCore/BaseCore.csproj</c> 的 PublishJobHost 目标），
/// 单机部署只要把 <c>JobHost:Launch</c> 打开，宿主启动就拉起该子进程、宿主停止就结束它，
/// 用户只需要照看一个 Windows 服务/一个控制台窗口。
///
/// 关键点：
/// <list type="bullet">
/// <item>子进程的开关与地址用命令行参数覆盖（<c>--JobHost:Enabled=true</c> 等），
/// 所以发布目录里的 <c>jobhost.appsettings.json</c> 保持默认 false 也没关系，不需要每次发布后手改配置。</item>
/// <item>数据库连接串、令牌、任务接口基址都从宿主配置里带过去，两边永远一致。</item>
/// <item>宿主退出时连同子进程树一起 <c>Kill(entireProcessTree: true)</c>，避免残留占着 5299 端口。</item>
/// </list>
/// </remarks>
public sealed class JobHostLaunchService : IHostedService, IDisposable
{
    /// <summary>发布时 JobHost 所在子目录名。</summary>
    public const string DefaultFolder = "Job";

    private const string ExecutableName = "BaseCore.JobHost.exe";

    private readonly IConfiguration _configuration;
    private readonly ILogger<JobHostLaunchService> _logger;
    private readonly object _logLock = new();
    private Process? _process;

    /// <summary>构造。</summary>
    public JobHostLaunchService(
        IConfiguration configuration,
        ILogger<JobHostLaunchService> logger)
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
                "[JobHost] 已开启 JobHost:Launch，但没找到调度服务可执行文件：{Path}（发布 BaseCore 时会自动带上 Job 子目录）",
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
                "[JobHost] 已随宿主启动调度服务（进程 {Pid}，目录 {Folder}），界面与接口地址：{Url}",
                process.Id,
                folder,
                GetString("PublicUrl") ?? "http://127.0.0.1:5299");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[JobHost] 启动调度服务失败（{Folder}）", folder);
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
                _logger.LogInformation("[JobHost] 已结束随宿主启动的调度服务进程（{Pid}）", process.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[JobHost] 结束调度服务进程失败（可能已自行退出）");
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
        var arguments = new List<string> { "--JobHost:Enabled=true" };

        // 监听地址与对外地址分开：PublicUrl 可能带固定段（/job），不能当 listen url 传给 Kestrel。
        var urls = SideHostPaths.ListenUrls(_configuration, SideHostPaths.JobSection, SideHostPaths.JobDefaultOrigin);
        if (!string.IsNullOrWhiteSpace(urls))
        {
            arguments.Add($"--JobHost:Urls={urls}");
        }

        var apiBaseUrl = GetString("ApiBaseUrl");
        if (!string.IsNullOrWhiteSpace(apiBaseUrl))
        {
            arguments.Add($"--JobHost:ApiBaseUrl={apiBaseUrl}");
        }

        // 调度服务自己的登录页会把账号密码代理回 BaseCore 的 /api/auth/login，
        // 「会话是否还有效」也要回问 /api/Auth/Session；宿主换端口/换域名而这里不跟着变，
        // 表现就是「调度服务页面登录不了」。所以与 PrintHost/ReportHost 一样显式透传。
        var baseCoreBaseUrl = GetString("BaseCoreBaseUrl");
        if (!string.IsNullOrWhiteSpace(baseCoreBaseUrl))
        {
            arguments.Add($"--JobHost:BaseCoreBaseUrl={baseCoreBaseUrl}");
        }

        // 验签配置随宿主走：下游（如 PMCase）用 HS256 对称密钥，与 BaseCore 仓库里的
        // RS256 公钥 jwt.json 不是一回事；不跟着传，调度服务页面拿到的令牌一律「签名不正确」。
        // 相对路径按子进程的程序目录（contentRoot）解析，所以 "..\jwt.json" 指父目录那份。
        var jwtFile = GetString("JwtFile");
        if (!string.IsNullOrWhiteSpace(jwtFile))
        {
            arguments.Add($"--JobHost:JwtFile={jwtFile}");
        }

        var token = GetString("Token");
        if (!string.IsNullOrWhiteSpace(token))
        {
            arguments.Add($"--JobHost:Token={token}");
        }

        var tenantId = GetString("TenantId");
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            arguments.Add($"--JobHost:TenantId={tenantId}");
        }

        // 调度服务直连同一个数据库：优先宿主自己的 ConnectionString，
        // 否则退回 ConnectionStrings:Default（演示/单库部署基本都是这一种）。
        var connectionString = GetString("ConnectionString");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = _configuration.GetConnectionString("Default");
        }

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            arguments.Add($"--JobHost:ConnectionString={connectionString}");
        }

        var dbType = GetString("DbType");
        if (!string.IsNullOrWhiteSpace(dbType))
        {
            arguments.Add($"--JobHost:DbType={dbType}");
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
        var value = _configuration[$"{JobHostOptions.SectionName}:{key}"];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private bool GetBool(string key)
    {
        return _configuration.GetValue<bool>($"{JobHostOptions.SectionName}:{key}");
    }

    /// <summary>把子进程输出落到 Job\host.*.log（宿主自己的日志里只有一行「已启动」）。</summary>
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
            // 日志落盘失败不影响调度，忽略（子进程本身的输出会在停止时丢失）
        }
    }
}

/// <summary>「随宿主拉起调度服务」的注册入口。</summary>
public static class JobHostLauncherExtensions
{
    /// <summary>
    /// 注册 <see cref="JobHostLaunchService"/>：宿主启动时按 <c>JobHost:Launch</c> 拉起 <c>Job\BaseCore.JobHost.exe</c>。
    /// </summary>
    public static IServiceCollection AddBaseCoreJobHostLauncher(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IHostedService, JobHostLaunchService>();
        return services;
    }
}
