using BaseCore.Redis;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 图形验证码
    /// </summary>
    [ApiDescriptionSettings("验证码", Tag = "验证码", Description = "图形验证码（生成 / 校验）")]
    [AllowAnonymous]
    public class CaptchaController(ICaptchaService CaptchaService) : IDynamicApiController
    {
        /// <summary>
        /// 生成验证码：返回 captchaId + PNG 的 Data URL，文本只存服务端 Redis
        /// </summary>
        /// <param name="data">尺寸与字符个数</param>
        /// <returns>验证码标识与图片</returns>
        [HttpPost]
        [AllowAnonymous]
        public async Task<CaptchaImageOut> Get(CaptchaGetRequest data)
        {
            var request = data ?? new CaptchaGetRequest();
            var result = await CaptchaService.CreateAsync(request.Width, request.Height, request.CodeLength);

            return new CaptchaImageOut
            {
                CaptchaId = result.CaptchaId ?? string.Empty,
                Base64Image = result.Base64Image,
                ExpiresInSeconds = result.ExpiresInSeconds
            };
        }

        /// <summary>
        /// 校验验证码（一次性：校验后即失效；登录接口会自动调用，前端可提前自检）
        /// </summary>
        /// <param name="data">验证码标识与用户输入</param>
        /// <returns>是否匹配</returns>
        [HttpPost]
        [AllowAnonymous]
        public async Task<bool> Verify(CaptchaVerifyRequest data)
        {
            if (data is null)
            {
                return false;
            }

            return await CaptchaService.VerifyAsync(data.CaptchaId, data.Code);
        }
    }
}
