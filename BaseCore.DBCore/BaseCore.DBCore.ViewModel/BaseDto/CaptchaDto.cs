namespace BaseCore
{
    /// <summary>
    /// 取验证码请求体
    /// </summary>
    public class CaptchaGetRequest
    {
        /// <summary>
        /// 图片宽度（60~1000），默认 200
        /// </summary>
        public int Width { get; set; } = 200;

        /// <summary>
        /// 图片高度（30~400），默认 80
        /// </summary>
        public int Height { get; set; } = 80;

        /// <summary>
        /// 字符个数（1~12），默认 4
        /// </summary>
        public int CodeLength { get; set; } = 4;
    }

    /// <summary>
    /// 校验验证码请求体
    /// </summary>
    public class CaptchaVerifyRequest
    {
        /// <summary>
        /// 验证码标识（取验证码接口返回的 captchaId）
        /// </summary>
        public string CaptchaId { get; set; } = string.Empty;

        /// <summary>
        /// 用户输入的验证码（不区分大小写）
        /// </summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>
    /// 验证码图片输出
    /// </summary>
    /// <remarks>
    /// 故意不回传验证码文本——文本只存在服务端 Redis 里，客户端拿图片去识别或交给用户输入。
    /// </remarks>
    public class CaptchaImageOut
    {
        /// <summary>
        /// 验证码标识，校验时原样回传
        /// </summary>
        public string CaptchaId { get; set; } = string.Empty;

        /// <summary>
        /// 可直接用于 &lt;img src&gt; 的 Data URL
        /// </summary>
        public string Base64Image { get; set; } = string.Empty;

        /// <summary>
        /// 有效期（秒）
        /// </summary>
        public int ExpiresInSeconds { get; set; }
    }
}
