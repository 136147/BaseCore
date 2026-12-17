using BaseCore.Core.Middle;
using BaseCore.DBCore.Domain;
using BaseCore.Biz.Domain.Service.AI;
using BaseCore.Biz.Domain.Service.AI.Voice;
using BaseCore.Biz.Domain.Service.Search;
using Furion;
using Microsoft.Extensions.DependencyInjection;

namespace BaseCore.Biz.Domain;

/// <summary>
/// Biz（管理面）模块的装配入口。
/// </summary>
/// <remarks>
/// 2026-11 解耦：<see cref="ILoginPermissionCache"/> 的默认实现 <see cref="LoginPermissionCache"/>
/// 原来放在 <c>BaseCore.Core</c>，因为「只有 Core 拿得到 LoginCacheService」；但它要读的
/// 角色/菜单/授权服务全在 Biz.Domain，继续留在 Core 就形成 <c>Core → Biz.Domain</c> 反向依赖
/// （Core 是横切层，不该知道业务模块）。现在实现搬到 Biz.Domain，由本启动器显式注册：
/// 接口仍留在 DBCore.Domain，Core 只依赖接口，宿主装配时两边的类型都能解析到。
/// </remarks>
public class DomainStartup : AppStartup
{
    /// <summary>
    /// 注册角色授权变更后的登录会话权限码刷新器（契约见 <see cref="ILoginPermissionCache"/>）。
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<ILoginPermissionCache, LoginPermissionCache>();
        // 在线会话写入口：Core 的登录缓存只认 IOnlineSessionGateway（见该接口注释），实现在本模块。
        services.AddScoped<IOnlineSessionGateway, OnlineSessionGateway>();

        // 接口令牌校验：JwtHandler 只认 IApiTokenAuthenticator（见该接口注释），实现同样在本模块。
        services.AddScoped<IApiTokenAuthenticator, ApiTokenAuthenticator>();

        // 报表执行器：SQL / 外部库 / HTTP 三种数据集统一走 IReportRunner。
        services.AddScoped<IReportRunner, ReportRunner>();

        // AI 助手：设置读 SYS_CONFIG 平台行，对话走 OpenAI 兼容的 HttpClient（不保存上下文）。
        services.AddScoped<AiSettingsStore>();
        services.AddScoped<AiChatClient>();
        services.AddHttpClient(AiChatClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(120));

        // AI 接口日志：ApiAccessLogFilter 只记「带 API 令牌」的调用，管理端 JWT 调用不落库；
        // 宠物对话/语音听写/测试连接自己补一条 SYS_OPERATION_LOG（模块「AI 助手」）。
        services.AddScoped<AiInvocationLogger>();

        // 离线语音：Vosk 的 Model 加载一次就很贵（几十 MB 模型 + 原生库），进程内单例缓存
        services.AddSingleton<VoskSpeechEngine>();

        // 报表订阅调度：宿主内后台轮询到期订阅，生成快照并写执行日志（不依赖 JobHost）。
        services.AddHostedService<ReportSubscriptionWorker>();

        // 报表收藏：个人维度的收藏/取消收藏，不单独建菜单按钮（见下方权限码登记）。
        services.AddScoped<ISysReportFavoriteService, SysReportFavoriteService>();

        // 报表组件库：看板设计器的可复用组件模板（增删改查按控制器名推导权限码）。
        services.AddScoped<ISysReportComponentService, SysReportComponentService>();

        // Elasticsearch：设置存 SYS_CONFIG 平台行（appsettings 只是备用默认值），在「平台配置」页保存后立即生效，
        // 所以设置读取器与客户端都要按请求解析（客户端内部持有连接池，按「地址+认证+超时」签名复用，签名变了才重建）。
        services.AddScoped<ElasticsearchSettingsStore>();
        services.AddScoped<IElasticSearchService, ElasticSearchService>();

        // 报表自定义动作的权限码（动作名不属于 list/add/upd/del 约定，必须显式登记）。
        // 抽成 public 静态方法是为了让 BaseCore.SelfTest 在没有宿主时也能跑一次登记，
        // 否则「接口权限码覆盖率」会把这些动作判成推导不出权限码。
        RegisterPermissionCodes();
    }

    /// <summary>
    /// 报表相关自定义动作的权限码登记（运行期从 <see cref="ConfigureServices"/> 调一次，
    /// 自检进程由 <c>BaseCore.SelfTest</c> 直接调一次）。
    /// </summary>
    public static void RegisterPermissionCodes()
    {
        PermissionMapRegistry.Register("SysReportDataset.Test", "sys_report_dataset:test", "sys_report_dataset:list");
        PermissionMapRegistry.Register("SysReportDataset.Preview", "sys_report_dataset:test", "sys_report_dataset:list");
        PermissionMapRegistry.Register("SysReportDataset.TestCrossTenant", "plat_report:cross_tenant");
        PermissionMapRegistry.Register("SysReport.Run", "sys_report:run", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.RunCrossTenant", "plat_report:cross_tenant");
        PermissionMapRegistry.Register("SysReport.Publish", "sys_report:publish", "sys_report:upd");
        // 发布对话框要拉「可挂靠的父菜单」，能发布的人就能看这份候选列表
        PermissionMapRegistry.Register("SysReport.MenuTargets", "sys_report:publish", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.Unpublish", "sys_report:unpublish", "sys_report:upd");
        PermissionMapRegistry.Register("SysReport.GetByCode", "sys_report:run", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.RunByCode", "sys_report:run", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.RunByCodeCrossTenant", "plat_report:cross_tenant");
        PermissionMapRegistry.Register("SysReport.ExportByCode", "sys_report:export", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.ExportPdfByCode", "sys_report:export", "sys_report:list");
        PermissionMapRegistry.Register("SysReport.PrintByCode", "sys_report:run", "sys_report:list");
        PermissionMapRegistry.Register("SysReportSubscription.Run", "sys_report_subscription:run", "sys_report_subscription:upd");
        PermissionMapRegistry.Register("SysReportSubscription.Logs", "sys_report_subscription:list");
        PermissionMapRegistry.Register("SysReportSubscription.Download", "sys_report_subscription:list");

        // 分享链接属于「改报表配置」：能编辑报表的人就能生成/停用/重置链接，不单独造 sys_report:share 按钮。
        PermissionMapRegistry.Register("SysReportShare.Ensure", "sys_report:upd");
        PermissionMapRegistry.Register("SysReportShare.SetEnabled", "sys_report:upd");
        PermissionMapRegistry.Register("SysReportShare.SetExpiry", "sys_report:upd");
        PermissionMapRegistry.Register("SysReportShare.Reset", "sys_report:upd");

        // 收藏是个人动作：能看报表列表的人都能收藏，不额外造权限码与按钮。
        PermissionMapRegistry.Register("SysReportFavorite.List", "sys_report:list");
        PermissionMapRegistry.Register("SysReportFavorite.Toggle", "sys_report:list");

        // 平台「运维管理 → 打印模板」跨租户总览的「归属租户」下拉：
        // 能看列表的人就能看归属候选，不额外造按钮（页签按钮见 DBSeedService.EnsurePlatformPrintTemplateMenu）。
        PermissionMapRegistry.Register("SysPrintTemplate.Tenants", "sys_print_template:list");

        // App 版本更新：Load / UploadPackage / Publish 不属于 list/add/upd/del 约定动词，
        // 不登记就推导不出权限码（等于接口没校验）。按钮权限码见
        // DBSeedService.EnsurePlatformAppReleaseMenu 里建的页签按钮。
        PermissionMapRegistry.Register("SysAppRelease.Load", "sys_app_release:list");
        // 保存一个接口同时承担新增与修改：两个按钮任一勾上都能保存
        PermissionMapRegistry.Register("SysAppRelease.Save", "sys_app_release:add", "sys_app_release:upd");
        PermissionMapRegistry.Register("SysAppRelease.UploadPackage", "sys_app_release:upload", "sys_app_release:upd");
        PermissionMapRegistry.Register("SysAppRelease.Publish", "sys_app_release:publish", "sys_app_release:upd");

        // AI 助手设置：只有平台管理员改（控制器里再校一次平台身份），按钮挂在「平台配置」页签下。
        PermissionMapRegistry.Register("UiAi.LoadSettings", "plat_config:ai");
        PermissionMapRegistry.Register("UiAi.SaveSettings", "plat_config:ai");
        PermissionMapRegistry.Register("UiAi.ClearApiKey", "plat_config:ai");
        PermissionMapRegistry.Register("UiAi.Test", "plat_config:ai");
        PermissionMapRegistry.Register("UiAi.ListModels", "plat_config:ai");
        // 对话与状态是每个登录用户都要用的自服务动作（见 JwtHandler.SelfServiceActions），不占权限码。

        // Elasticsearch 运维接口：动作名不属于 list/add/upd/del 约定，显式登记（按钮挂在「平台配置」页签下）。
        // 设置读取/保存与状态/检索按「能看见卡片」授权；测试连接与建索引属于运维写操作，各自一个按钮码。
        PermissionMapRegistry.Register("UiElasticsearch.LoadSettings", "ui_elasticsearch:settings");
        PermissionMapRegistry.Register("UiElasticsearch.SaveSettings", "ui_elasticsearch:save");
        PermissionMapRegistry.Register("UiElasticsearch.Status", "ui_elasticsearch:status");
        PermissionMapRegistry.Register("UiElasticsearch.Test", "ui_elasticsearch:test");
        PermissionMapRegistry.Register("UiElasticsearch.EnsureIndex", "ui_elasticsearch:ensure_index");
        PermissionMapRegistry.Register("UiElasticsearch.Search", "ui_elasticsearch:search");
    }
}
