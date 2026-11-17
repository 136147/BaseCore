using BaseCore.Core.Middle;
using BaseCore.DBCore.Domain;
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

        // 报表订阅调度：宿主内后台轮询到期订阅，生成快照并写执行日志（不依赖 JobHost）。
        services.AddHostedService<ReportSubscriptionWorker>();

        // 报表收藏：个人维度的收藏/取消收藏，不单独建菜单按钮（见下方权限码登记）。
        services.AddScoped<ISysReportFavoriteService, SysReportFavoriteService>();

        // 报表组件库：看板设计器的可复用组件模板（增删改查按控制器名推导权限码）。
        services.AddScoped<ISysReportComponentService, SysReportComponentService>();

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
    }
}
