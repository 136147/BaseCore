using BaseCore.Base.Domain;

using Furion.DatabaseAccessor;
using Furion.DynamicApiController;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 授权服务
    /// </summary>
    [ApiDescriptionSettings("授权服务", Tag = "授权服务", Description = "授权服务")]
    public class AuthController(IAuthService AuthService) : IDynamicApiController
    {

        /// <summary>
        /// 登录接口
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        [AllowAnonymous]
        [UnitOfWork]
        public async Task<LoginOutDto> Login(LoginDto data)
        {
            return await AuthService.Login(data);
        }

        /// <summary>
        /// 登出接口，解析Token就行了
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Logout()
        {
            return await AuthService.Logout();
        }

        /// <summary>
        /// 注册接口
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        [AllowAnonymous]
        [UnitOfWork]
        public async Task<bool> Register(RegisterDto data)
        {
            return await AuthService.Register(data);
        }

        /// <summary>
        /// 验证Token有效性（客户端进入主页前调用，确认Token未过期且用户状态正常）
        /// </summary>
        [HttpPost]
        public async Task<LoginOutDto> Validate(ValidateReqDto data)
        {
            return await AuthService.Validate(data);
        }

        /// <summary>
        /// 会话存活校验：当前访问令牌背后的登录会话是否还在（在 = true）
        /// </summary>
        /// <remarks>
        /// 给「只有 jwt.json 公钥、看不到 Redis 登录缓存」的外部应用（定时任务 5299、打印 5399）用的。
        /// 它们自己验签只能看出「签名对、没过期」，后台退出登录后本地令牌依旧有效，表现就是
        /// 「后台退了、刷新外部应用页面还能看到数据」。本接口不做任何业务，答案就是鉴权链本身：
        /// <c>JwtHandler</c> 会校验登录缓存存在且缓存里的 Token 与请求令牌一致，会话被退掉必然 401，
        /// 外部应用据此清掉自己的 Cookie 并提示重新登录。返回值只有 true，不携带用户信息。
        /// </remarks>
        [HttpPost]
        public bool Session()
        {
            return true;
        }

        /// <summary>
        /// 令牌续期：用访问令牌 + 刷新令牌换一对新令牌（访问令牌可已过期）
        /// </summary>
        /// <remarks>
        /// 匿名访问，因为典型调用时机就是“访问令牌刚好过期”，此时请求带不上有效的 Authorization 头。
        /// 安全性由刷新令牌与访问令牌的配对校验保证（只有刷新令牌、没有原访问令牌换不出新令牌），
        /// 并且续期成功后新令牌会写回登录缓存，旧令牌下一次请求即被判为无效。
        /// </remarks>
        [HttpPost]
        [AllowAnonymous]
        public async Task<TokenRenewResult> Renew(TokenRenewDto data)
        {
            return await AuthService.Renew(data);
        }

    }
}
