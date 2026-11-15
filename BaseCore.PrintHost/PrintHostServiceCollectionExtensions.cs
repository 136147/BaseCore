using BaseCore.PrintHost.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BaseCore.PrintHost;

/// <summary>
/// PrintHost 的服务注册扩展。
/// </summary>
/// <remarks>
/// <para>
/// 打印宿主是**薄 UI 宿主**：不连数据库、不持有模板与任务数据。模板正文（.rtpf）、参数定义、打印任务
/// 全部在 BaseCore（<c>SYS_PRINT_TEMPLATE</c> / <c>SYS_PRINT_TASK</c> / <c>SYS_FILE</c>），
/// 这里只放「页面 + 交互 + HTTP 代理」，租户隔离与权限都由 BaseCore 判定。
/// </para>
/// <para>
/// <see cref="AddBaseCorePrintHost"/> 注册配置与到 BaseCore 的 HTTP 客户端（含 <see cref="PrintCoreProxy"/>）；
/// <see cref="AddPrintHostWeb"/> 只在独立运行时调用，补齐 Cookie 加密、令牌校验与 Blazor 组件服务。
/// </para>
/// </remarks>
public static class PrintHostServiceCollectionExtensions
{
    /// <summary>
    /// 注册打印宿主内核：配置绑定 + 访问 BaseCore 的 HttpClient + 代理。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="configuration">配置（读取 <c>PrintHost</c> 节）。</param>
    public static IServiceCollection AddBaseCorePrintHost(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PrintHostOptions.SectionName).Get<PrintHostOptions>() ?? new PrintHostOptions();

        services.Configure<PrintHostOptions>(configuration.GetSection(PrintHostOptions.SectionName));

        services.AddHttpContextAccessor();

        // 访问 BaseCore 的统一客户端（登录代理、模板/任务代理共用）
        services.AddHttpClient(PrintCoreProxy.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds <= 0 ? 30 : options.RequestTimeoutSeconds);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BaseCore.PrintHost/1.0");
        });

        services.AddSingleton<PrintCoreProxy>();

        return services;
    }

    /// <summary>
    /// 注册独立运行所需的 Web 侧服务（加密 Cookie、令牌校验、Blazor 组件）。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="configuration">配置。</param>
    public static IServiceCollection AddPrintHostWeb(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDataProtection().SetApplicationName("BaseCore.PrintHost");

        services.AddSingleton<PrintHostJwtValidator>();
        services.AddSingleton<PrintHostTokenCookie>();

        // 会话存活守卫：本服务只验签、看不到 BaseCore 的登录缓存，靠它定期回问「这个会话还在不在」，
        // 否则后台退出登录后本服务仍会一直认那张旧令牌（页面刷新照样满屏数据）。
        services.AddSingleton<PrintHostSessionGuard>();

        // /print 与 /design 是 Razor 组件页（静态 SSR：外壳由服务端渲染，表格/预览/打印的交互仍在页面 JS 里），
        // 所以这里注册本宿主唯一的一套 Blazor 组件服务；后台管理面（BaseCore.Admin）已整体移除，
        // 不会再出现两套 MapRazorComponents 重复注册 /_blazor/*（AmbiguousMatchException）的问题。
        services.AddRazorComponents()
            .AddInteractiveServerComponents();

        // 令牌校验不走 ASP.NET 的认证处理器：PrintHostAuthMiddleware 直接用 PrintHostJwtValidator 验签。
        // 这里只注册认证骨架，让管道里的 UseAuthentication()/UseAuthorization() 可用（无默认方案，不参与校验）。
        services.AddAuthentication();

        return services;
    }
}
