using System;
using System.IO;
using System.Text;
using LogHelper;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using MsLogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace BaseCore.Core.Logging
{
    /// <summary>
    /// 日志接入：Serilog 作为主通道，<c>LogSaveHelper</c> 的文件队列降级为兜底
    /// </summary>
    /// <remarks>
    /// <para>
    /// 背景：老实现只有 <c>LogSaveHelper</c>——静态队列往 <c>Data/{类型}/{类型}-yyyyMMdd.txt</c> 写纯文本，
    /// 没有级别、没有结构化字段、异常靠吞，接不了采集器也做不了按级别过滤。
    /// 这里给宿主装 Serilog（控制台 + 按天滚动文件），再把 <see cref="LogSink.Handler"/> 接上，
    /// 于是所有 <c>LogSave*</c> 调用变成结构化事件；<b>不装 Serilog 的消费方仍旧写文件</b>，行为不变。
    /// </para>
    /// <para>
    /// 配置：
    /// <list type="bullet">
    /// <item><c>BaseCore:Logging:Enabled</c>（默认 <c>true</c>）关掉即完全回到文件日志（等价扁平开关 <c>BaseCore:EnableLogging</c>）；</item>
    /// <item><c>BaseCore:Logging:FileEnabled</c>（默认 <c>true</c>）/ <c>BaseCore:Logging:Path</c>（默认 <c>Data/logs/basecore-.log</c>）；</item>
    /// <item>给了 <c>Serilog</c> 配置节就完全按那节来（<c>ReadFrom.Configuration</c>），否则用内置默认模板。</item>
    /// </list>
    /// </para>
    /// </remarks>
    public static class BaseCoreLoggingExtensions
    {
        /// <summary>默认输出模板（与老文本日志的观感保持接近：时间、级别、分类、消息、异常）</summary>
        public const string DefaultOutputTemplate =
            "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}";

        /// <summary>日志器分类名（Serilog 侧 <c>Category</c> 属性同时记录老日志的「类型」）</summary>
        public const string LoggerCategory = "BaseCore.LogSaveHelper";

        /// <summary>
        /// 结构化日志是否生效（由 <see cref="AddBaseCoreLogging"/> 写入）。
        /// </summary>
        /// <remarks>
        /// <c>UseBaseCore</c> 里的 <see cref="BindLogSink"/> 必须看这个值：只关 Serilog 而照样把
        /// <see cref="LogSink.Handler"/> 接到 <c>ILoggerFactory</c>，结果是消息走默认控制台、文件反而丢了，
        /// 既不结构化也不再落盘。
        /// </remarks>
        public static bool Enabled { get; private set; } = true;

        /// <summary>
        /// 给 <see cref="WebApplicationBuilder"/> 装上 Serilog（失败不影响启动，退回文件日志）
        /// </summary>
        /// <param name="builder">宿主构建器</param>
        /// <param name="enabled">是否启用；<c>false</c> 时不接管 <c>LogSaveHelper</c></param>
        public static WebApplicationBuilder AddBaseCoreLogging(this WebApplicationBuilder builder, bool enabled = true)
        {
            Enabled = enabled;

            if (!enabled)
            {
                LogSink.Handler = null;
                return builder;
            }

            try
            {
                builder.Host.UseSerilog((context, loggerConfiguration) =>
                    Configure(loggerConfiguration, context.Configuration, context.HostingEnvironment));
            }
            catch (Exception ex)
            {
                // 日志系统装不上不能挡住启动：保持文件日志，控制台留一行提示
                Console.WriteLine($"[BaseCore] 提示：Serilog 初始化失败，已退回 Data/ 下的文本日志：{ex.Message}");
                LogSink.Handler = null;
            }

            return builder;
        }

        /// <summary>
        /// 把 <see cref="LogSink.Handler"/> 接到 <paramref name="services"/> 里的 <see cref="ILoggerFactory"/>
        /// </summary>
        /// <remarks>幂等；在 <c>UseBaseCore()</c> 装配早期调用，保证此后连 <c>DBInit</c> 的日志都走结构化通道</remarks>
        public static void BindLogSink(IServiceProvider services)
        {
            if (!Enabled || LogSink.IsAttached)
            {
                return;
            }

            var loggerFactory = services.GetService<ILoggerFactory>();
            if (loggerFactory is null)
            {
                return;
            }

            var appLogger = loggerFactory.CreateLogger(LoggerCategory);

            LogSink.Handler = (category, level, message, exception) =>
            {
                var msLevel = ToLogLevel(level);

                // 交给结构化日志的级别过滤：被过滤掉也算「已接管」，不能再写一遍文件
                if (!appLogger.IsEnabled(msLevel))
                {
                    return true;
                }

                appLogger.Log(msLevel, exception, "[{Category}] {LogMessage}", category, message);
                return true;
            };
        }

        private static void Configure(LoggerConfiguration loggerConfiguration, IConfiguration configuration, IHostEnvironment environment)
        {
            loggerConfiguration
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", environment.ApplicationName)
                // 业务异常是「预期内的失败」（密码错、单号重复、状态不允许…），不应当进错误日志：
                // 否则 Furion 的 UnitOfWorkAttribute 回滚事务时会把 BusinessException 连同 30 行堆栈
                // 打成 [ERR]，正常业务拒绝淹没真正的故障。响应体里已经有 bizCode + message。
                .Filter.ByExcluding(logEvent => logEvent.Exception is BusinessException)
                // Furion 的 UnitOfWorkAttribute 每个写请求都会打一对提示日志
                // （[Database Transaction] Starting a new transaction. / Transaction committed successfully.），
                // 生产日志里纯属噪音；只静音这两条 Warning，回滚失败（Error）仍保留。
                .Filter.ByExcluding(logEvent =>
                    logEvent.Level == LogEventLevel.Warning &&
                    logEvent.MessageTemplate.Text.StartsWith("[Database Transaction]", StringComparison.Ordinal));

            // 显式给了 Serilog 配置节：完全按配置来，内置默认不掺和
            if (configuration.GetSection("Serilog").Exists())
            {
                loggerConfiguration.ReadFrom.Configuration(configuration);
                return;
            }

            var fileEnabled = configuration.GetValue("BaseCore:Logging:FileEnabled", true);
            var filePath = configuration.GetValue<string?>("BaseCore:Logging:Path");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                filePath = Path.Combine(AppContext.BaseDirectory, "Data", "logs", "basecore-.log");
            }

            loggerConfiguration
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
                .MinimumLevel.Override("System", LogEventLevel.Warning)
                .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
                .WriteTo.Console(outputTemplate: DefaultOutputTemplate);

            if (fileEnabled)
            {
                loggerConfiguration.WriteTo.File(
                    path: filePath,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14,
                    shared: true,
                    encoding: Encoding.UTF8,
                    outputTemplate: DefaultOutputTemplate);
            }
        }

        private static MsLogLevel ToLogLevel(LogSinkLevel level) => level switch
        {
            LogSinkLevel.Trace => MsLogLevel.Trace,
            LogSinkLevel.Debug => MsLogLevel.Debug,
            LogSinkLevel.Information => MsLogLevel.Information,
            LogSinkLevel.Warning => MsLogLevel.Warning,
            LogSinkLevel.Error => MsLogLevel.Error,
            LogSinkLevel.Critical => MsLogLevel.Critical,
            _ => MsLogLevel.Information
        };
    }
}
