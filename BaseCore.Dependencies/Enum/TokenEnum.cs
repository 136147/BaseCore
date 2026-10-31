using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// Token关键字
    /// </summary>
    public abstract class TokenEnum
    {
        /// <summary>
        /// Token
        /// </summary>
        public const string Token = "Token";

        /// <summary>
        /// Authorization
        /// </summary>
        public const string Authorization = "Authorization";

        /// <summary>
        /// X-Authorization-请求头的刷新Token
        /// </summary>
        public const string XAuthorization = "X-Authorization";

        /// <summary>
        /// access-token
        /// </summary>
        public const string TokenHeader = "access-token";

        /// <summary>
        /// RefreshToken
        /// </summary>
        public const string RefreshToken = "RefreshToken";

        /// <summary>
        /// RefreshTokenTime
        /// </summary>
        public const string RefreshTokenTime = "RefreshTime";

        /// <summary>
        /// RefreshToken刷新次数
        /// </summary>
        public const string RfTokenNums = "RfTokenNums";

        /// <summary>
        /// x-access-token
        /// </summary>
        public const string RfTokenHeader = "x-access-token";


        /// <summary>
        /// Token内容的分隔符
        /// </summary>
        public const string SplitStr = "|";

        /// <summary>
        /// 用户ID
        /// </summary>
        public const string UserId = "UserId";

        /// <summary>
        /// 租户ID
        /// </summary>
        public const string TenantId = "TenantId";

        /// <summary>
        /// 角色ID列表
        /// </summary>
        public const string RoleIds = "RoleIds";

        /// <summary>
        /// 菜单ID列表
        /// </summary>
        public const string MenuIds = "MenuIds";

        /// <summary>
        /// 设备类型
        /// </summary>
        public const string DeviceType = "DeviceType";

        /// <summary>
        /// 授权ID列表
        /// </summary>
        public const string PermissionIds = "PermissionIds";

        /// <summary>
        /// OnlineId
        /// </summary>
        public const string OnlineId = "OnlineId";

        /// <summary>
        /// 平台角色ID列表
        /// </summary>
        public const string PlatformRoleIds = "PlatformRoleIds";

        /// <summary>
        /// 平台菜单ID列表
        /// </summary>
        public const string PlatformMenuIds = "PlatformMenuIds";

        /// <summary>
        /// 平台权限ID列表
        /// </summary>
        public const string PlatformPermissionIds = "PlatformPermissionIds";

        /// <summary>
        /// 是否平台用户
        /// </summary>
        public const string IsPlatformUser = "IsPlatformUser";

    }
}
