
using BaseCore.DBCore.Domain;
using Furion;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 获取当前请求的数据获取
    /// </summary>
    public static class HttpContextHelper
    {
        #region 请求IP

        /// <summary>
        /// 请求里面的IPv4
        /// </summary>
        public static string RequestIpv4
        {
            get
            {
                // 后台任务/启动初始化等无 HTTP 请求的场景下 App.HttpContext 为 null，直接返回空而不是抛 NRE
                var httpContext = App.HttpContext;
                if (httpContext == null)
                {
                    return string.Empty;
                }

                var result = httpContext.GetRemoteIpAddressToIPv4();
                if (string.IsNullOrWhiteSpace(result))
                {
                    result = (httpContext.Connection.RemoteIpAddress?.MapToIPv4()).ToStringN();
                }
                return result;
            }
        }

        /// <summary>
        /// 请求里面的IPv6
        /// </summary>
        public static string RequestIpv6
        {
            get
            {
                var httpContext = App.HttpContext;
                if (httpContext == null)
                {
                    return string.Empty;
                }

                return (httpContext.Connection.RemoteIpAddress?.MapToIPv6()).ToStringN();
            }
        }

        #endregion

        #region Token里面的信息

        /// <summary>
        /// Token里面的用户ID
        /// </summary>
        public static decimal UserId
        {
            get
            {
                var userIdStr = App.User?.FindFirstValue(ClaimTypes.NameIdentifier);

                // 同时检查 null 和 空白字符串
                if (string.IsNullOrWhiteSpace(userIdStr))
                    return 0;

                // 安全转换
                if (decimal.TryParse(userIdStr, out decimal userId))
                    return userId;

                return 0;
            }
        }


        /// <summary>
        /// 平台管理员“切换到的租户”（请求头 X-Act-Tenant）
        /// </summary>
        /// <remarks>
        /// 平台管理员平时是跨租户的（ConnInit 对它不加租户过滤），但「基础数据」页需要“以模板租户的身份”维护
        /// 一套标准数据：新增的行要落到模板租户、查询也只能看到模板租户的行。
        /// 这个请求头就是那个身份开关，只有平台管理员 + 模板租户才会被接受（校验在 ConnInit 与本属性）。
        /// </remarks>
        public static string ActTenantId
        {
            get
            {
                var raw = App.HttpContext?.Request?.Headers["X-Act-Tenant"].ToString();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return string.Empty;
                }

                // 只有平台管理员能切换身份；且只允许切到「基础数据模板租户」——
                // 允许任意租户会把“跨租户维护”这个口子放大成数据越权，没必要。
                var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
                if (!isPlatformUser)
                {
                    return string.Empty;
                }

                var value = raw.Trim();
                return string.Equals(value, TenantInitService.TemplateTenantCode, StringComparison.OrdinalIgnoreCase)
                    ? TenantInitService.TemplateTenantCode
                    : string.Empty;
            }
        }

        /// <summary>
        /// 外部前端（打印服务）显式声明的「工作租户」（请求头 X-Print-Tenant）
        /// </summary>
        /// <remarks>
        /// 打印服务允许平台管理员从后台票据进入。平台令牌本身是跨租户的（ConnInit 不加租户过滤），
        /// 如果不在打印模板查询上补一层等值过滤，列表会把**所有租户**的模板混在一起。
        /// 这里只收平台身份 + 非空、非 PLATFORM 的租户编码；租户身份的请求一律忽略该头。
        /// </remarks>
        public static string PrintTenantId
        {
            get
            {
                var raw = App.HttpContext?.Request?.Headers["X-Print-Tenant"].ToString();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return string.Empty;
                }

                var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
                if (!isPlatformUser)
                {
                    return string.Empty;
                }

                var value = raw.Trim();
                return string.Equals(value, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : value;
            }
        }

        /// <summary>
        /// 当前租户ID（令牌里的租户，登录缓存与令牌校验都以它为准）
        /// </summary>
        public static string TenantId => App.User?.FindFirstValue(TokenEnum.TenantId) ?? string.Empty;

        /// <summary>
        /// 当前请求是不是平台身份（令牌 claim <see cref="TokenEnum.IsPlatformUser"/>）
        /// </summary>
        /// <remarks>
        /// 平台身份**不受全局租户过滤器约束**（跨租户可见），所以「这块数据该落到/该取自哪个租户」
        /// 必须由调用方自己写成显式等值条件，否则会一次拿到所有租户的行。
        /// 无 HTTP 上下文（后台任务、启动初始化）时返回 false。
        /// </remarks>
        public static bool IsPlatformUser =>
            string.Equals(App.User?.FindFirstValue(TokenEnum.IsPlatformUser), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 数据归属租户ID：平台「基础数据」页带了 X-Act-Tenant 时以它为准，否则等于 <see cref="TenantId"/>
        /// </summary>
        /// <remarks>
        /// 只有“数据落在哪个租户”这一层用这个属性（租户过滤器、新增行的 TenantId 赋值）；
        /// 令牌校验、缓存键、日志仍然用 <see cref="TenantId"/>——
        /// 否则平台管理员带头上来的请求会因为“缓存键里的租户变了”被判成「授权已失效」。
        /// </remarks>
        public static string DataTenantId => string.IsNullOrWhiteSpace(ActTenantId) ? TenantId : ActTenantId;

        /// <summary>
        /// 设备登录类型
        /// </summary>
        public static DeviceTypeEnum DeviceType => Convert.ToInt32((App.User?.FindFirstValue(TokenEnum.DeviceType) ?? "1")).ToEnum<DeviceTypeEnum>(DeviceTypeEnum.Web);

        /// <summary>
        /// Token 里的角色ID集合（登录时用 <see cref="TokenEnum.SplitStr"/> 拼接）
        /// </summary>
        public static List<decimal> RoleIds => ParseIds(App.User?.FindFirstValue(TokenEnum.RoleIds));

        /// <summary>
        /// Token 里的系统菜单ID集合（租户侧导航用）
        /// </summary>
        public static List<decimal> MenuIds => ParseIds(App.User?.FindFirstValue(TokenEnum.MenuIds));

        /// <summary>
        /// Token 里的平台菜单ID集合（平台侧导航用）
        /// </summary>
        public static List<decimal> PlatformMenuIds => ParseIds(App.User?.FindFirstValue(TokenEnum.PlatformMenuIds));

        /// <summary>
        /// Token 里的系统权限ID集合
        /// </summary>
        public static List<decimal> PermissionIds => ParseIds(App.User?.FindFirstValue(TokenEnum.PermissionIds));

        /// <summary>
        /// Token 里的平台权限ID集合
        /// </summary>
        public static List<decimal> PlatformPermissionIds => ParseIds(App.User?.FindFirstValue(TokenEnum.PlatformPermissionIds));

        /// <summary>
        /// 把 TokenEnum.SplitStr 分隔的ID串解析成十进制集合（空串/非法项/0 一律丢弃并去重）
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        private static List<decimal> ParseIds(string? value)
        {
            var result = new List<decimal>();
            if (string.IsNullOrWhiteSpace(value))
            {
                return result;
            }

            foreach (var item in value.Split(TokenEnum.SplitStr, StringSplitOptions.RemoveEmptyEntries))
            {
                if (decimal.TryParse(item, out var id) && id > 0 && !result.Contains(id))
                {
                    result.Add(id);
                }
            }

            return result;
        }

        #endregion

    }
}
