using Furion;

namespace BaseCore.Redis
{
    /// <summary>
    /// 图形验证码缓存服务：负责"生成 + 落 Redis + 一次性校验"
    /// </summary>
    public interface ICaptchaService
    {
        /// <summary>
        /// 验证码有效期（秒）
        /// </summary>
        int ExpirySeconds { get; }

        /// <summary>
        /// 生成验证码并写入缓存
        /// </summary>
        /// <param name="width">图片宽度</param>
        /// <param name="height">图片高度</param>
        /// <param name="codeLength">字符个数</param>
        /// <returns>含 <c>CaptchaId</c> / 文本 / 图片字节的结果</returns>
        Task<CaptchaResult> CreateAsync(int width = 200, int height = 80, int codeLength = 4);

        /// <summary>
        /// 校验验证码（校验即失效，不论成功与否都不允许重复使用）
        /// </summary>
        /// <param name="captchaId">验证码标识</param>
        /// <param name="code">用户输入</param>
        /// <returns>是否匹配</returns>
        Task<bool> VerifyAsync(string captchaId, string code);

        /// <summary>
        /// 主动删除验证码缓存
        /// </summary>
        /// <param name="captchaId">验证码标识</param>
        /// <returns>是否删除成功</returns>
        Task<bool> RemoveAsync(string captchaId);

        /// <summary>
        /// 读取缓存中的验证码文本（诊断/测试用，业务代码不要用它做校验）
        /// </summary>
        /// <param name="captchaId">验证码标识</param>
        /// <returns>验证码文本；已过期或不存在时返回 null</returns>
        Task<string?> GetCodeAsync(string captchaId);
    }

    /// <summary>
    /// 图形验证码缓存服务实现
    /// </summary>
    /// <remarks>
    /// 独立使用 <c>Redis:CaptchaDb</c>（默认 2）：验证码生命周期短、数量大，
    /// 和登录缓存（1）/分布式锁（3）/流水号（4）/用户缓存（5）分开，
    /// 清理或迁移时不会互相影响。
    /// </remarks>
    public class CaptchaService : RedisService, ICaptchaService
    {
        /// <summary>
        /// 验证码默认库号
        /// </summary>
        public const int DefaultDb = 2;

        private static readonly CaptchaGenerator Generator = CaptchaGenerator.Default;

        /// <summary>
        /// 初始化验证码服务
        /// </summary>
        public CaptchaService() : base(AppSettingsConfigHelper.CaptchaDb)
        {
        }

        /// <inheritdoc />
        public int ExpirySeconds => AppSettingsConfigHelper.CaptchaExpirySeconds;

        /// <inheritdoc />
        public async Task<CaptchaResult> CreateAsync(int width = 200, int height = 80, int codeLength = 4)
        {
            var result = Generator.Generate(width, height, codeLength);
            var captchaId = Guid.NewGuid().ToString("N");

            var expiry = ExpirySeconds > 0 ? ExpirySeconds : 120;
            await SetTTLAsync(BuildKey(captchaId), result.Code, expiry, keepTtl: false);

            result.CaptchaId = captchaId;
            result.ExpiresInSeconds = expiry;

            return result;
        }

        /// <inheritdoc />
        public async Task<bool> VerifyAsync(string captchaId, string code)
        {
            if (string.IsNullOrWhiteSpace(captchaId) || string.IsNullOrWhiteSpace(code))
            {
                return false;
            }

            var key = BuildKey(captchaId);
            var cached = await GetStringAsync(key);

            //一次性使用：先取再删，防止同一张验证码被反复尝试
            await DeleteKeyAsync(key);

            return cached is not null
                && string.Equals(cached.Trim(), code.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <inheritdoc />
        public Task<bool> RemoveAsync(string captchaId)
        {
            if (string.IsNullOrWhiteSpace(captchaId))
            {
                return Task.FromResult(false);
            }

            return DeleteKeyAsync(BuildKey(captchaId));
        }

        /// <inheritdoc />
        public Task<string?> GetCodeAsync(string captchaId)
        {
            if (string.IsNullOrWhiteSpace(captchaId))
            {
                return Task.FromResult<string?>(null);
            }

            return GetStringAsync(BuildKey(captchaId));
        }

        // 2026-11：验证码键也带应用前缀（AppKeyScope）。虽然验证码 id 是随机 guid，
        // 理论上不会撞，但同机多应用共库时运维按前缀清理/统计要一致，统一加。
        private static string BuildKey(string captchaId) => AppKeyScope.Scope(AppSettingsConfigHelper.CaptchaKeyPrefix + captchaId);
    }
}
