using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// MinIO 服务端随站点启动（读取站点根目录的 minio.json，找到后拉起 minio.exe）。
    /// <para>
    /// 为什么放在【文件存储模块】里：MinIO 只服务于文件存储，站点没接文件模块时不该被牵连；
    /// 而这个类只实现 <see cref="IHostedService"/>，Furion 的 AddAppHostedService 会自动登记它，
    /// 宿主（BaseCore）无需再写一行注册代码。
    /// </para>
    /// <para>
    /// 设计约束（重要）：
    /// 1) 任何失败都只记日志、不抛异常——MinIO 起不来不能把站点也带崩；
    /// 2) 只结束“自己拉起来的”进程，手工启动的 MinIO 不受影响；
    /// 3) 端口已经能连上时默认跳过启动，避免重复起两个实例抢 9000 端口。
    /// </para>
    /// </summary>
    public sealed class MinioServerLauncher(IHostEnvironment Environment, ILogger<MinioServerLauncher> Logger)
        : IHostedService, IDisposable
    {
        /// <summary>
        /// 配置文件名（站点根目录 / 程序目录下）
        /// </summary>
        public const string ConfigFileName = "minio.json";

        private Process? _process;
        private MinioServerOptions? _options;

        /// <inheritdoc />
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                await StartCoreAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                // 兜底：MinIO 的任何问题都不允许影响站点启动
                Logger.LogWarning(ex, "[MinIO] 随站点启动失败，已跳过");
            }
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken)
        {
            StopChild();

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public void Dispose() => StopChild();

        #region 内部实现

        /// <summary>
        /// 真正的启动流程
        /// </summary>
        private async Task StartCoreAsync(CancellationToken cancellationToken)
        {
            var configPath = FindConfigFile();
            if (configPath is null)
            {
                Logger.LogInformation("[MinIO] 未找到 {File}，跳过自启动", ConfigFileName);
                return;
            }

            var options = ReadOptions(configPath);
            if (options is null)
            {
                return;
            }

            if (!options.Enabled)
            {
                Logger.LogInformation("[MinIO] {File} 中 Enabled=false，跳过自启动", ConfigFileName);
                return;
            }

            _options = options;

            var exePath = ResolvePath(options.ExePath, AppContext.BaseDirectory);
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                Logger.LogWarning("[MinIO] 找不到 minio 可执行文件：{Path}，跳过自启动（检查 {File} 的 ExePath）", exePath, ConfigFileName);
                return;
            }

            var dataPath = ResolvePath(options.DataPath, AppContext.BaseDirectory);
            if (string.IsNullOrWhiteSpace(dataPath))
            {
                Logger.LogWarning("[MinIO] {File} 的 DataPath 为空，跳过自启动", ConfigFileName);
                return;
            }

            try
            {
                Directory.CreateDirectory(dataPath);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "[MinIO] 无法创建数据目录：{Path}，跳过自启动", dataPath);
                return;
            }

            var address = string.IsNullOrWhiteSpace(options.Address) ? ":9000" : options.Address.Trim();
            var port = ParsePort(address) ?? 9000;

            if (options.SkipWhenPortInUse && await CanConnectAsync(port, cancellationToken))
            {
                Logger.LogInformation("[MinIO] 端口 {Port} 已有服务在运行（可能是手工启动的 MinIO），跳过自启动", port);
                return;
            }

            var startInfo = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            };

            // 用 ArgumentList 逐个传参，避免路径里有空格时手工拼引号出错
            startInfo.ArgumentList.Add("server");
            startInfo.ArgumentList.Add(dataPath);
            startInfo.ArgumentList.Add("--address");
            startInfo.ArgumentList.Add(address);

            if (!string.IsNullOrWhiteSpace(options.ConsoleAddress))
            {
                startInfo.ArgumentList.Add("--console-address");
                startInfo.ArgumentList.Add(options.ConsoleAddress!.Trim());
            }

            // MinIO 官方已用 MINIO_ROOT_USER/MINIO_ROOT_PASSWORD 取代旧的 ACCESS_KEY/SECRET_KEY
            if (!string.IsNullOrWhiteSpace(options.RootUser))
            {
                startInfo.Environment["MINIO_ROOT_USER"] = options.RootUser;
            }

            if (!string.IsNullOrWhiteSpace(options.RootPassword))
            {
                startInfo.Environment["MINIO_ROOT_PASSWORD"] = options.RootPassword;
            }

            var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

            process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    Logger.LogInformation("[MinIO] {Line}", e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    Logger.LogWarning("[MinIO] {Line}", e.Data);
                }
            };
            process.Exited += (_, _) =>
            {
                Logger.LogWarning("[MinIO] 进程已退出（ExitCode={Code}），文件存储若使用 Minio 提供方将不可用", SafeExitCode(process));
            };

            if (!process.Start())
            {
                Logger.LogWarning("[MinIO] 进程启动失败：{Path}", exePath);
                process.Dispose();
                return;
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            _process = process;

            Logger.LogInformation("[MinIO] 已随站点启动：{Exe} server {Data} --address {Address}", exePath, dataPath, address);

            // 等一下端口可连接再继续：让启动日志更能反映真实状态，但超时也不阻塞站点
            var readySeconds = options.ReadyTimeoutSeconds > 0 ? options.ReadyTimeoutSeconds : 30;
            var deadline = DateTime.UtcNow.AddSeconds(readySeconds);
            while (DateTime.UtcNow < deadline)
            {
                if (process.HasExited)
                {
                    Logger.LogWarning("[MinIO] 启动后立即退出（ExitCode={Code}），请检查数据目录/端口/凭证配置", SafeExitCode(process));
                    return;
                }

                if (await CanConnectAsync(port, cancellationToken))
                {
                    Logger.LogInformation("[MinIO] 已就绪：http://127.0.0.1:{Port}", port);
                    return;
                }

                await Task.Delay(500, cancellationToken);
            }

            Logger.LogWarning("[MinIO] {Seconds} 秒内端口 {Port} 仍不可连接，继续启动站点（MinIO 可能稍后才就绪）", readySeconds, port);
        }

        /// <summary>
        /// 关闭子进程：只处理自己拉起来的那个
        /// </summary>
        private void StopChild()
        {
            var process = _process;
            _process = null;

            if (process is null)
            {
                return;
            }

            var stopWithSite = _options?.StopWithSite ?? true;

            try
            {
                if (!process.HasExited)
                {
                    if (!stopWithSite)
                    {
                        Logger.LogInformation("[MinIO] StopWithSite=false，站点停止后保留 MinIO 进程（PID={Pid}）", process.Id);
                        process.Dispose();
                        return;
                    }

                    process.Kill(entireProcessTree: true);
                    Logger.LogInformation("[MinIO] 已随站点停止");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "[MinIO] 结束进程失败");
            }
            finally
            {
                process.Dispose();
            }
        }

        /// <summary>
        /// 按约定顺序查找配置文件：站点内容根目录 → 程序目录
        /// </summary>
        private string? FindConfigFile()
        {
            var candidates = new[]
            {
                TryCombine(Environment.ContentRootPath, ConfigFileName),
                TryCombine(AppContext.BaseDirectory, ConfigFileName)
            };

            foreach (var candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// 读取并反序列化配置（允许 JSON 注释与尾逗号）
        /// </summary>
        private MinioServerOptions? ReadOptions(string configPath)
        {
            try
            {
                var json = File.ReadAllText(configPath);
                var options = JsonSerializer.Deserialize<MinioServerOptions>(json, JsonOptions);

                return options ?? new MinioServerOptions();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "[MinIO] 解析 {Path} 失败，跳过自启动", configPath);
                return null;
            }
        }

        /// <summary>
        /// 相对路径按给定基准目录解析成绝对路径
        /// </summary>
        private static string? ResolvePath(string? path, string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var trimmed = path.Trim();

            return Path.IsPathRooted(trimmed) ? trimmed : Path.GetFullPath(Path.Combine(baseDirectory, trimmed));
        }

        /// <summary>
        /// 从 "--address" 形式的地址里取端口：支持 ":9000"、"127.0.0.1:9000"、"localhost:9000"
        /// </summary>
        private static int? ParsePort(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return null;
            }

            var index = address.LastIndexOf(':');
            if (index < 0 || index == address.Length - 1)
            {
                return null;
            }

            return int.TryParse(address[(index + 1)..], out var port) ? port : null;
        }

        /// <summary>
        /// 端口是否已经能连上（1 秒超时，避免启动被拖住）
        /// </summary>
        private static async Task<bool> CanConnectAsync(int port, CancellationToken cancellationToken)
        {
            try
            {
                using var client = new TcpClient();

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(1));

                await client.ConnectAsync("127.0.0.1", port, timeout.Token);

                return client.Connected;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string SafeExitCode(Process process)
        {
            try
            {
                return process.HasExited ? process.ExitCode.ToString() : "?";
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static string? TryCombine(string? directory, string fileName)
            => string.IsNullOrWhiteSpace(directory) ? null : Path.Combine(directory, fileName);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true
        };

        #endregion

        /// <summary>
        /// minio.json 的结构（站点启动时读取）
        /// </summary>
        public sealed class MinioServerOptions
        {
            /// <summary>
            /// 是否随站点启动 MinIO
            /// </summary>
            public bool Enabled { get; set; } = true;

            /// <summary>
            /// minio.exe 路径；相对路径按站点根目录解析
            /// </summary>
            public string? ExePath { get; set; }

            /// <summary>
            /// 数据目录；不存在时自动创建
            /// </summary>
            public string? DataPath { get; set; }

            /// <summary>
            /// 服务地址（如 ":9000"、"127.0.0.1:9000"）
            /// </summary>
            public string? Address { get; set; } = ":9000";

            /// <summary>
            /// Web 控制台地址（为空则不加 --console-address）
            /// </summary>
            public string? ConsoleAddress { get; set; } = ":9001";

            /// <summary>
            /// 访问凭证：用户名（写成 MINIO_ROOT_USER）
            /// </summary>
            public string? RootUser { get; set; } = "Admin";

            /// <summary>
            /// 访问凭证：密码（写成 MINIO_ROOT_PASSWORD，至少 8 位）
            /// </summary>
            public string? RootPassword { get; set; } = "Admin1234";

            /// <summary>
            /// 等端口可连接的最长秒数
            /// </summary>
            public int ReadyTimeoutSeconds { get; set; } = 30;

            /// <summary>
            /// 站点停止时是否一并结束本进程拉起的 MinIO
            /// </summary>
            public bool StopWithSite { get; set; } = true;

            /// <summary>
            /// 端口已被占用时是否跳过启动
            /// </summary>
            public bool SkipWhenPortInUse { get; set; } = true;
        }
    }
}
