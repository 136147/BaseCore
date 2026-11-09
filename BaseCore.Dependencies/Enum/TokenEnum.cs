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
        /// 管理后台界面会话标识（可选包 BaseCore.Admin 的 Cookie 身份携带的 claim）。
        /// 该身份只用于渲染管理页面，不携带 JWT，因此不参与接口级授权；
        /// 与 <c>BaseCore.Admin.Infrastructure.UiClaims.SessionId</c> 的字面量必须保持一致。
        /// </summary>
        public const string UiSessionId = "ui_sid";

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
        /// 登录会话标识（每次登录生成一个）。
        /// 登录缓存按「租户:用户:设备类型:会话」存放，同一账号在多台设备上登录时各自一份缓存，
        /// 这样「单点登录」关闭时新登录不会覆盖旧会话的缓存槽位，旧界面的令牌仍然有效；
        /// 「单点登录」打开时登录流程会主动清理该账号的其它会话。
        /// </summary>
        public const string LoginSessionId = "lcid";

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
