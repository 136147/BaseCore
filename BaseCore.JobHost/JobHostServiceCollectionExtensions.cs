using BaseCore.JobHost.Data;
using BaseCore.JobHost.Jobs;
using BaseCore.JobHost.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace BaseCore.JobHost;

/// <summary>
/// JobHost 的服务注册扩展。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="AddBaseCoreJobHost"/> 是 BaseCore 进程内复用的入口（BaseCore/Program.cs 在
/// <c>JobHost:AutoStart=true</c> 时调用），**签名与命名空间不能变**：只注册调度器与数据访问，
/// 不注册任何 HTTP 端点、不监听端口。
/// </para>
/// <para>
/// <see cref="AddJobHostWeb"/> 只在独立运行时（本工程的 <c>Program</c>）调用，负责页面与 JSON API 用到的服务。
/// </para>
/// </remarks>
public static class JobHostServiceCollectionExtensions
{
    /// <summary>
    /// 注册调度器与数据访问（直连数据库，不再走 HTTP 拉任务）。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="configuration">配置（读取 <c>JobHost</c> 节）。</param>
    public static IServiceCollection AddBaseCoreJobHost(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(JobHostOptions.SectionName).Get<JobHostOptions>() ?? new JobHostOptions();

        services.Configure<JobHostOptions>(configuration.GetSection(JobHostOptions.SectionName));

        // 数据访问：一个 SqlSugarScope 单例（不注册 ISqlSugarClient，避免顶掉 BaseCore 自己的注册）
        services.AddSingleton<IJobDatabase, JobDatabase>();
        services.AddSingleton<JobStore>();

        // 执行结果回传：POST BaseCore 的 /api/UiJobReport/Report（汇总直接更新，明细进 basecore.job.log 队列）。
        // 没配 JobHost:Token 时 JobReportClient.IsConfigured=false，JobStore 会退回直写数据库。
        services.AddHttpClient(JobReportClient.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BaseCore.JobHost/1.0");
        });
        services.AddSingleton<JobReportClient>();

        // 执行链路：HttpJob → JobRunner → JobHttpInvoker → JobStore
        services.AddSingleton<JobHttpInvoker>();
        services.AddSingleton<JobRunner>();
        services.AddSingleton<JobSchedulerManager>();

        services.AddHttpClient(JobHttpInvoker.ClientName, client =>
        {
            // 每个任务自己控制超时（CancellationTokenSource），HttpClient 本身不能有超时
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BaseCore.JobHost/1.0");
        });

        var maxConcurrency = options.MaxConcurrency <= 0 ? 4 : options.MaxConcurrency;

        services.AddQuartz(quartz =>
        {
            quartz.SchedulerId = "BaseCore.JobHost";
            quartz.SchedulerName = "BaseCore Job Scheduler";
            quartz.UseDefaultThreadPool(threadPool => threadPool.MaxConcurrency = maxConcurrency);
        });
        services.AddQuartzHostedService(hosted => hosted.WaitForJobsToComplete = false);

        // 每 PollIntervalSeconds 秒从 SYS_JOB 同步一次触发器
        services.AddHostedService<JobSyncService>();

        // 每 ManualPollSeconds 秒认领一次「立即执行」请求（后台按钮只写库，由这里触发）
        services.AddHostedService<ManualTriggerService>();

        return services;
    }

    /// <summary>
    /// 注册独立运行所需的 Web 侧服务（加密 Cookie、令牌校验、登录代理用的 HttpClient）。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="configuration">配置。</param>
    public static IServiceCollection AddJobHostWeb(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDataProtection().SetApplicationName("BaseCore.JobHost");

        services.AddSingleton<JobHostJwtValidator>();
        services.AddSingleton<JobHostTokenCookie>();

        // 会话存活守卫：令牌过得了本地验签不代表后台还认它（退出登录只删 BaseCore 的 Redis 缓存）
        services.AddSingleton<JobHostSessionGuard>();

        // 登录页代理调用 BaseCore 的 /api/auth/login
        services.AddHttpClient(JobHostEndpoints.BaseCoreClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BaseCore.JobHost/1.0");
        });

        return services;
    }
}
