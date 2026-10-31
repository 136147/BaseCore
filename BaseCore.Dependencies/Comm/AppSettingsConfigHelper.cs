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
        public static ushort WorkerId => App.GetConfig<ushort>("IdGenerator:WorkerId");

        /// <summary>
        /// 是否启用访问限制
        /// </summary>
        public static bool IsUseIpRateLimit => App.GetConfig<bool>("IpRateLimiting:Use");

        #region Redis相关

        /// <summary>
        /// 验证码Redis库
        /// </summary>
        public static int CaptchaDb => App.GetConfig<int>("Redis:CaptchaDb");

        /// <summary>
        /// 分布式锁缓存Redis库
        /// </summary>
        public static int DlsDb => App.GetConfig<int>("Redis:DlsDb");

        /// <summary>
        /// 流水号缓存Redis库
        /// </summary>
        public static int SequenceDb => App.GetConfig<int>("Redis:SequenceDb");

        /// <summary>
        /// 登录缓存Redis库
        /// </summary>
        public static int LoginDb => App.GetConfig<int>("Redis:LoginDb");

        /// <summary>
        /// Redis连接字符串
        /// </summary>
        public static string RedisConnStr => App.GetConfig<string>("Redis:ConnectionString");

        /// <summary>
        /// 分布式锁的时间-分钟
        /// </summary>
        public static int DlsDbTime => App.GetConfig<int>("Redis:DlsDbTime");

        /// <summary>
        /// 菜单缓存Redis库
        /// </summary>
        public static int UserDb => App.GetConfig<int>("Redis:UserDb");

        /// <summary>
        /// 用户缓存的时间-分钟
        /// </summary>
        public static int UserDbTime => App.GetConfig<int>("Redis:UserDbTime");

        /// <summary>
        /// 用户Token缓存刷新次数，超出限制则让其重新登录，避免长时间在线
        /// </summary>
        public static int UserTokenRfTime => App.GetConfig<int>("Redis:UserTokenRfTime");

        #endregion

        #region Elasticsearch

        public static string EsUrl => App.GetConfig<string>("Elasticsearch:Url") ?? "http://localhost:9200";
        public static string EsIndexName => App.GetConfig<string>("Elasticsearch:IndexName") ?? "family_members";

        #endregion

        #region Neo4j

        public static string Neo4jUrl => App.GetConfig<string>("Neo4j:Url") ?? "bolt://localhost:7687";
        public static string Neo4jUser => App.GetConfig<string>("Neo4j:User") ?? "neo4j";
        public static string Neo4jPassword => App.GetConfig<string>("Neo4j:Password") ?? "password";
        public static string Neo4jDatabase => App.GetConfig<string>("Neo4j:Database") ?? "neo4j";

        #endregion

        #region 安全相关

        /// <summary>
        /// 是否启用平台接口隔离：平台管理接口（Plat* 控制器）只允许平台身份令牌访问。
        /// 默认开启，避免租户令牌越权调用平台管理接口。
        /// </summary>
        public static bool UsePlatApiIsolation => App.GetConfig<bool?>("Security:UsePlatApiIsolation") ?? true;

        /// <summary>
        /// 是否启用接口级权限码校验：按 “控制器:动作” 约定（如 sys_user:add）比对登录缓存中的权限集合。
        /// 默认开启；如历史数据缺少权限码可临时置为 false。
        /// </summary>
        public static bool UsePermissionCodeCheck => App.GetConfig<bool?>("Security:UsePermissionCodeCheck") ?? true;

        /// <summary>
        /// 不参与权限码校验的控制器（如登录、平台登录等基础控制器）
        /// </summary>
        public static string[] PermissionCheckSkipControllers =>
            App.GetConfig<string[]>("Security:PermissionCheckSkipControllers") ?? new[] { "Auth", "PlatAuth" };

        /// <summary>
        /// 初始化数据库时给内置账号（admin/guest）设置的初始密码。
        /// 建议仅用于开发环境；留空时自动生成随机密码并写入日志文件，请在生产环境中使用。
        /// </summary>
        public static string InitAdminPassword => App.GetConfig<string>("Security:InitAdminPassword");

        /// <summary>
        /// 是否初始化演示账号（tenantadmin 家族用户 / platadmin 平台管理员）。
        /// 仅用于测试阶段，生产环境必须置为 false。
        /// </summary>
        public static bool InitDemoAccounts => App.GetConfig<bool?>("Security:InitDemoAccounts") ?? false;

        /// <summary>
        /// 是否启用全局租户数据过滤器：对带租户上下文的非平台请求，
        /// 自动在 SQL 上追加 TenantId 条件（TenantId 为空的全局数据仍可见）。
        /// 默认开启；排查问题或做跨租户运维时可临时置为 false。
        /// </summary>
        public static bool UseGlobalTenantFilter => App.GetConfig<bool?>("Security:UseGlobalTenantFilter") ?? true;

        #endregion

    }
}
