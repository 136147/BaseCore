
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
        /// Token里面的租户ID
        /// </summary>
        public static string TenantId => App.User?.FindFirstValue(TokenEnum.TenantId) ?? string.Empty;

        /// <summary>
        /// 设备登录类型
        /// </summary>
        public static DeviceTypeEnum DeviceType => Convert.ToInt32((App.User?.FindFirstValue(TokenEnum.DeviceType) ?? "1")).ToEnum<DeviceTypeEnum>(DeviceTypeEnum.Web);

        #endregion

    }
}
