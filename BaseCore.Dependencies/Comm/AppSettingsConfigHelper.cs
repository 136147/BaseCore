using Furion;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// appsettings.json配置文件获取值
    /// </summary>
    public static class AppSettingsConfigHelper
    {
        /// <summary>
        /// WorkerId
        /// </summary>
        public static ushort WorkerId => ConfigAccessor.Get<ushort>("IdGenerator:WorkerId");

        /// <summary>
        /// 是否启用访问限制
        /// </summary>
        public static bool IsUseIpRateLimit => ConfigAccessor.Get<bool>("IpRateLimiting:Use");

        #region Redis相关

        /// <summary>
        /// 分布式锁缓存Redis库
        /// </summary>
        public static int DlsDb => ConfigAccessor.Get<int>("Redis:DlsDb");

        /// <summary>
        /// 流水号缓存Redis库
        /// </summary>
        public static int SequenceDb => ConfigAccessor.Get<int>("Redis:SequenceDb");

        /// <summary>
        /// 登录缓存Redis库
        /// </summary>
        public static int LoginDb => ConfigAccessor.Get<int>("Redis:LoginDb");

        /// <summary>
        /// 图形验证码缓存Redis库（默认 2，独立于登录/分布式锁/流水号/用户缓存）
        /// </summary>
        public static int CaptchaDb => ConfigAccessor.Get<int?>("Redis:CaptchaDb") ?? 2;

        /// <summary>
        /// 验证码有效期-秒（默认 120）
        /// </summary>
        public static int CaptchaExpirySeconds => ConfigAccessor.Get<int?>("Redis:CaptchaExpirySeconds") ?? 120;

        /// <summary>
        /// 验证码缓存键前缀（默认 "Captcha:"）
        /// </summary>
        public static string CaptchaKeyPrefix => ConfigAccessor.Get<string>("Redis:CaptchaKeyPrefix") ?? "Captcha:";

        /// <summary>
        /// Redis连接字符串
        /// </summary>
        public static string RedisConnStr => ConfigAccessor.Get<string>("Redis:ConnectionString");

        /// <summary>
        /// 分布式锁的时间-分钟
        /// </summary>
        public static int DlsDbTime => ConfigAccessor.Get<int>("Redis:DlsDbTime");

        /// <summary>
        /// 菜单缓存Redis库
        /// </summary>
        public static int UserDb => ConfigAccessor.Get<int>("Redis:UserDb");

        /// <summary>
        /// 用户缓存的时间-分钟
        /// </summary>
        public static int UserDbTime => ConfigAccessor.Get<int>("Redis:UserDbTime");

        /// <summary>
        /// 用户Token缓存刷新次数，超出限制则让其重新登录，避免长时间在线
        /// </summary>
        public static int UserTokenRfTime => ConfigAccessor.Get<int>("Redis:UserTokenRfTime");

        #endregion

        #region Elasticsearch

        /// <summary>
        /// Elasticsearch 总开关：关掉时服务接口一律返回「未启用」，不会去连 9200（部署机没装 ES 也不报错）。
        /// </summary>
        public static bool EsEnabled => ConfigAccessor.Get<bool>("Elasticsearch:Enabled");

        public static string EsUrl => ConfigAccessor.Get<string>("Elasticsearch:Url") ?? "http://localhost:9200";
        public static string EsIndexName => ConfigAccessor.Get<string>("Elasticsearch:IndexName") ?? "family_members";

        /// <summary>基础认证账号（8.x 默认开了安全，空 = 不认证）</summary>
        public static string? EsUsername => ConfigAccessor.Get<string>("Elasticsearch:Username");

        public static string? EsPassword => ConfigAccessor.Get<string>("Elasticsearch:Password");

        /// <summary>单次请求超时秒数（ES 不通时不要让界面干等）</summary>
        public static int EsTimeoutSeconds
        {
            get
            {
                var value = ConfigAccessor.Get<int>("Elasticsearch:TimeoutSeconds");
                return value <= 0 ? 10 : value;
            }
        }

        /// <summary>检索默认每页条数（界面不给分页时用）</summary>
        public static int EsDefaultPageSize
        {
            get
            {
                var value = ConfigAccessor.Get<int>("Elasticsearch:DefaultPageSize");
                return value <= 0 ? 20 : value;
            }
        }

        #endregion

        #region Neo4j

        public static string Neo4jUrl => ConfigAccessor.Get<string>("Neo4j:Url") ?? "bolt://localhost:7687";
        public static string Neo4jUser => ConfigAccessor.Get<string>("Neo4j:User") ?? "neo4j";
        public static string Neo4jPassword => ConfigAccessor.Get<string>("Neo4j:Password") ?? "password";
        public static string Neo4jDatabase => ConfigAccessor.Get<string>("Neo4j:Database") ?? "neo4j";

        #endregion

        #region 安全相关

        /// <summary>
        /// 是否启用平台接口隔离：平台管理接口（Plat* 控制器）只允许平台身份令牌访问。
        /// 默认开启，避免租户令牌越权调用平台管理接口。
        /// </summary>
        public static bool UsePlatApiIsolation => ConfigAccessor.Get<bool?>("Security:UsePlatApiIsolation") ?? true;

        /// <summary>
        /// 是否启用「服务端设备指纹」作为「一台设备只允许登录一个账户」的兜底判定键。
        /// <para>
        /// 指纹 = 客户端出口 IP + User-Agent，由服务端自己计算，客户端无法省略，用来防止
        /// 「登录时故意不带 / 每次换一个 DeviceId」绕过限制。
        /// </para>
        /// <para>
        /// 注意：如果部署在反向代理（Nginx 等）后面且没有配置 TrustedProxies / ForwardedHeaders，
        /// 所有请求的 IP 都会是代理地址，此时同浏览器的不同用户会被判成同一台设备而互相顶掉，
        /// 这种情况下应把本开关置为 false（客户端设备标识仍然生效）。
        /// </para>
        /// 默认开启。
        /// </summary>
        public static bool DeviceFingerprintEnabled => ConfigAccessor.Get<bool?>("Security:DeviceFingerprintEnabled") ?? true;

        /// <summary>
        /// 是否启用接口级权限码校验：按 “控制器:动作” 约定（如 sys_user:add）比对登录缓存中的权限集合。
        /// 默认开启；如历史数据缺少权限码可临时置为 false。
        /// </summary>
        public static bool UsePermissionCodeCheck => ConfigAccessor.Get<bool?>("Security:UsePermissionCodeCheck") ?? true;

        /// <summary>
        /// 不参与权限码校验的控制器（如登录、平台登录、验证码等基础控制器）
        /// </summary>
        public static string[] PermissionCheckSkipControllers =>
            ConfigAccessor.Get<string[]>("Security:PermissionCheckSkipControllers") ?? new[] { "Auth", "PlatAuth", "Captcha" };

        /// <summary>
        /// 初始化数据库时给内置账号（admin/guest）设置的初始密码。
        /// 建议仅用于开发环境；留空时自动生成随机密码并写入日志文件，请在生产环境中使用。
        /// </summary>
        public static string InitAdminPassword => ConfigAccessor.Get<string>("Security:InitAdminPassword");

        /// <summary>
        /// 是否初始化演示账号（tenantadmin 家族用户 / platadmin 平台管理员）。
        /// 仅用于测试阶段，生产环境必须置为 false。
        /// </summary>
        public static bool InitDemoAccounts => ConfigAccessor.Get<bool?>("Security:InitDemoAccounts") ?? false;

        /// <summary>
        /// 是否启用全局租户数据过滤器：对带租户上下文的非平台请求，
        /// 自动在 SQL 上追加 TenantId 条件（TenantId 为空的全局数据仍可见）。
        /// 默认开启；排查问题或做跨租户运维时可临时置为 false。
        /// </summary>
        public static bool UseGlobalTenantFilter => ConfigAccessor.Get<bool?>("Security:UseGlobalTenantFilter") ?? true;

        #endregion

        #region 后台界面（Ui 段）

        /// <summary>
        /// 是否启用内置后台界面。为 false 时下游项目可以完全不暴露 /admin 路由，
        /// 但 <c>POST /api/Ui/Profile</c> 仍可用（前端据此决定是否渲染入口）。
        /// </summary>
        public static bool UiEnabled => ConfigAccessor.Get<bool?>("Ui:Enabled") ?? false;

        /// <summary>
        /// 界面标题（显示在登录页与顶栏）
        /// </summary>
        public static string UiTitle => ConfigAccessor.Get<string?>("Ui:Title") ?? "BaseCore 管理后台";

        /// <summary>
        /// Logo 地址，留空时前端退化为文字标题
        /// </summary>
        public static string? UiLogo => ConfigAccessor.Get<string?>("Ui:Logo");

        /// <summary>
        /// 页脚文案
        /// </summary>
        public static string? UiFooter => ConfigAccessor.Get<string?>("Ui:Footer");

        /// <summary>
        /// 主色（Bootstrap CSS 变量值）
        /// </summary>
        public static string UiPrimaryColor => ConfigAccessor.Get<string?>("Ui:PrimaryColor") ?? "#0d6efd";

        /// <summary>
        /// 界面路由前缀（默认 /admin；改动后需与宿主 MapRazorComponents 的路径保持一致）
        /// </summary>
        public static string UiRoutePrefix => ConfigAccessor.Get<string?>("Ui:RoutePrefix") ?? "/admin";

        /// <summary>
        /// 是否允许租户账号在界面内切换租户（多租户 SaaS 场景）
        /// </summary>
        public static bool UiAllowTenantSwitch => ConfigAccessor.Get<bool?>("Ui:AllowTenantSwitch") ?? true;

        #endregion

    }
}
