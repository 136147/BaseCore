using BaseCore.Base.Domain;
using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 平台授权服务
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台授权", Description = "平台登录/登出")]
    public class PlatAuthController(IPlatAuthService PlatAuthService) : IDynamicApiController
    {
        /// <summary>
        /// 平台登录
        /// </summary>
        [HttpPost]
        [AllowAnonymous]
        [UnitOfWork]
        public async Task<PlatLoginOutDto> Login(PlatLoginDto data)
        {
            return await PlatAuthService.Login(data);
        }

        /// <summary>
        /// 平台登出
        /// </summary>
        [HttpPost]
        public async Task<bool> Logout()
        {
            return await PlatAuthService.Logout();
        }
    }
}
