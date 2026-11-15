using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace BaseCore.IntegrationTests;

/// <summary>
/// 端到端测试夹具：自起一个真实宿主（或复用已运行的宿主），并提供带令牌的 JSON 调用助手。
/// </summary>
/// <remarks>
/// <para>
/// 起宿主的两种方式：
/// ① 环境变量 <c>BASECORE_IT_BASEURL</c>（如 <c>http://localhost:30362</c>）——直接连已有实例；
/// ② 不设环境变量——在 <see cref="Port"/> 上拉起 <c>dotnet run --no-build</c> 的 BaseCore，
///    环境 Development（读 <c>appsettings.Development.json</c> 的本机库/Redis 配置），
///    关验证码、关 MQ、关种子写入，尽量少动本地库。
/// </para>
/// <para>
/// 宿主半小时内起不来（CI 没有 PostgreSQL/Redis、或本机依赖没开）时，夹具记下
/// <see cref="SkipReason"/>，各用例调 <see cref="RequireHost"/> 后 Assert.Skip —— 不留红。
/// </para>
/// </remarks>
public sealed class HostFixture : IAsyncLifetime
{
    /// <summary>自起宿主用的端口（刻意避开 30361/30362 的源码宿主与 5199 的演示服务）。</summary>
    private const int Port = 30991;

    private const string PlatformAccount = "platadmin";
    private const string PlatformPassword = "Plat@2026";

    private readonly List<string> _output = new();
    private readonly object _outputGate = new();
    private Process? _process;

    /// <summary>宿主根地址（无尾斜杠）。</summary>
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>HTTP 客户端（60 秒超时，不自动重定向）。</summary>
    public HttpClient Client { get; private set; } = null!;

    /// <summary>非空表示本机跑不了集成测试，用例应 Assert.Skip。</summary>
    public string? SkipReason { get; private set; }

    /// <summary>平台管理员令牌（登录一次，全组复用）。</summary>
    public string? Token { get; private set; }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };

        var external = Environment.GetEnvironmentVariable("BASECORE_IT_BASEURL");
        if (!string.IsNullOrWhiteSpace(external))
        {
            BaseUrl = external.TrimEnd('/');
            SkipReason = await ProbeAsync(TimeSpan.FromSeconds(20))
                ? null
                : $"外部宿主 {BaseUrl} 的 /health 无响应，跳过集成测试。";
            return;
        }

        var root = FindRepositoryRoot();
        if (root is null)
        {
            SkipReason = "找不到仓库根目录（BaseCore.slnx），跳过集成测试。";
            return;
        }

        BaseUrl = $"http://127.0.0.1:{Port}";

        // 上次没杀干净、端口上已经站着一个健康宿主：直接复用，避免端口冲突。
        if (await ProbeAsync(TimeSpan.FromSeconds(2)))
        {
            return;
        }

        if (!TryStartHost(root))
        {
            return;
        }

        if (!await ProbeAsync(TimeSpan.FromSeconds(180)))
        {
            SkipReason = "宿主 180 秒内没有就绪（本机 PostgreSQL / Redis 未启动？）。宿主最近输出：\n" + RecentOutput();
            KillHost();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        KillHost();
        Client?.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>用例开头的守卫：本机跑不了就动态跳过（xUnit v3 的 Assert.Skip 不会算失败）。</summary>
    public void RequireHost()
    {
        if (SkipReason is not null)
        {
            Assert.Skip(SkipReason);
        }
    }

    /// <summary>平台管理员登录（只登一次），返回 Bearer 令牌。</summary>
    public async Task<string> GetTokenAsync()
    {
        RequireHost();

        if (Token is not null)
        {
            return Token;
        }

        var body = new
        {
            account = PlatformAccount,
            password = PlatformPassword,
            deviceType = 0, // 未定义值会被 NormalizeDeviceType 归一为 Web
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };

        using var response = await Client.PostAsJsonAsync($"{BaseUrl}/api/PlatAuth/Login", body);
        var json = await response.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(json);
        var rootElement = doc.RootElement;
        var code = rootElement.TryGetProperty("code", out var codeElement) ? codeElement.GetInt32() : -1;
        if (code != 200)
        {
            Assert.Fail($"平台登录失败：HTTP {(int)response.StatusCode}，响应正文：{Truncate(json)}");
        }

        var token = rootElement.GetProperty("data").GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token), "平台登录返回的 token 为空。");
        Token = token;
        return Token;
    }

    /// <summary>带令牌的 JSON POST，返回解析好的响应外层（<c>{code,succeeded,data,message,timestamp}</c>）。</summary>
    public async Task<JsonElement> PostAsync(string path, object? body = null)
    {
        var (json, status) = await PostRawAsync(path, body);
        Assert.True(
            !string.IsNullOrWhiteSpace(json),
            $"{path} 返回空正文（HTTP {(int)status}）。");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>带令牌的 JSON POST，原样返回（正文, 状态码）；文件下载类接口用它。</summary>
    public async Task<(string Body, HttpStatusCode Status)> PostRawAsync(string path, object? body = null)
    {
        RequireHost();
        var token = await GetTokenAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}{path}");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        request.Content = JsonContent.Create(body ?? new { });

        using var response = await Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (text, response.StatusCode);
    }

    /// <summary>带令牌的 JSON POST，返回原始字节（导出/模板下载）。</summary>
    public async Task<(byte[] Bytes, HttpStatusCode Status, string? ContentType, string? FileName)> PostFileAsync(
        string path,
        object? body = null)
    {
        RequireHost();
        var token = await GetTokenAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}{path}");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        request.Content = JsonContent.Create(body ?? new { });

        using var response = await Client.SendAsync(request);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        return (
            bytes,
            response.StatusCode,
            response.Content.Headers.ContentType?.MediaType,
            response.Content.Headers.ContentDisposition?.FileName);
    }

    /// <summary>从统一响应外层取 <c>data</c>（缺失时直接判失败，错误信息带正文）。</summary>
    public static JsonElement DataOf(JsonElement root, string context)
    {
        var code = root.TryGetProperty("code", out var codeElement) ? codeElement.GetInt32() : -1;
        var message = root.TryGetProperty("message", out var messageElement) ? messageElement.ToString() : string.Empty;
        Assert.True(code == 200, $"{context} 失败：code={code}，message={message}，正文：{Truncate(root.GetRawText())}");
        Assert.True(root.TryGetProperty("data", out var data), $"{context} 响应里没有 data：{Truncate(root.GetRawText())}");
        return data;
    }

    /// <summary>响应正文截断（失败信息里别塞整份 JSON）。</summary>
    public static string Truncate(string text, int max = 600)
        => text.Length <= max ? text : text[..max] + "…";

    private bool TryStartHost(string root)
    {
        var workingDirectory = Path.Combine(root, "BaseCore");
        var projectPath = Path.Combine(workingDirectory, "BaseCore.csproj");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("Debug");
        startInfo.ArgumentList.Add("--no-launch-profile");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(projectPath);

        // Development：读 appsettings.Development.json 里的本机库/Redis 配置；
        // 关验证码（接口登录用不到）、关 MQ（不往 RabbitMQ 塞队列）、关种子写入（别动本地库）。
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
        startInfo.Environment["ASPNETCORE_URLS"] = BaseUrl;
        startInfo.Environment["Security__LoginCaptcha"] = "false";
        startInfo.Environment["Security__InitDemoAccounts"] = "false";
        startInfo.Environment["Messaging__Enabled"] = "false";
        startInfo.Environment["BaseCore__Schema__Seed"] = "false";

        try
        {
            _process = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            SkipReason = $"无法启动宿主进程（{ex.GetType().Name}）：{ex.Message}";
            return false;
        }

        if (_process is null)
        {
            SkipReason = "宿主进程没有启动（Process.Start 返回 null）。";
            return false;
        }

        _process.OutputDataReceived += (_, e) => AppendOutput(e.Data);
        _process.ErrorDataReceived += (_, e) => AppendOutput(e.Data);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        return true;
    }

    private void AppendOutput(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        lock (_outputGate)
        {
            _output.Add(line);
            if (_output.Count > 400)
            {
                _output.RemoveAt(0);
            }
        }
    }

    private string RecentOutput()
    {
        lock (_outputGate)
        {
            return _output.Count == 0 ? "（没有捕获到输出）" : string.Join('\n', _output);
        }
    }

    private async Task<bool> ProbeAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var response = await Client.GetAsync($"{BaseUrl}/health");
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // 还没监听：继续等
            }

            // 进程已经退出就没必要再等满超时
            if (_process is { HasExited: true })
            {
                return false;
            }

            await Task.Delay(500);
        }

        return false;
    }

    private void KillHost()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(10_000);
            }
        }
        catch (Exception)
        {
            // 关闭阶段的异常不影响测试结论
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }
    }

    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BaseCore.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
