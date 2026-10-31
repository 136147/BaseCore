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
        [HttpGet]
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

    }
}
