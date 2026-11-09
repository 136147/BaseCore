using BaseCore.DBCore.ViewModel;

using BaseCore.Redis;
using StackExchange.Redis;
using System;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace BaseCore
{
    /// <summary>
    /// 外部应用一次性票据服务（方案 A：票据 + 会话交换）
    /// </summary>
    /// <remarks>
    /// 背景：外部前端是独立部署的站点，跨域 iframe 里拿不到后台的 Cookie，
    /// 直接把自己的 JWT 拼进 URL 会落到浏览器历史、Referer 和对方服务端日志里。
    /// 做法：
    /// <list type="number">
    /// <item>后台前端（已登录）调 <c>POST /api/ExtAppTicket/Create</c>，服务端签发一个随机票据；</item>
    /// <item>票据只存 Redis（键 <c>ExtAppTicket:{ticket}</c>），TTL 60 秒，只允许兑换一次；</item>
    /// <item>票据绑定应用编码与来源 Origin，兑换时 <c>Origin</c> 不匹配直接拒绝，防止被别的站点顺走；</item>
    /// <item>外部前端拿到票据后调 <c>POST /api/ExtAppTicket/Exchange</c> 换成访问令牌。</item>
    /// </list>
    /// 注意：兑换出来的仍是「会话访问令牌」本身。原因是本项目一个「用户+设备」在 Redis 里只有一份会话
    /// （<see cref="LoginCacheService"/> 的 <c>LoginCache:{tenantId}:{userId}:{deviceType}</c>），
    /// JwtHandler 校验时会比对缓存里的 Token 与请求里的 Token，凭空铸造第二个短期令牌必须改造鉴权链。
    /// 票据这一层先把「令牌进 URL/日志」的暴露面收掉，令牌本身的生命周期改造见风险文档的后续方案。
    /// </remarks>
    public class ExtAppTicketService : RedisService
    {
        /// <summary>
        /// 票据有效期（秒）。外部页面加载 + 兑换一次足够，越短越好。
        /// </summary>
        public const int TicketTtlSeconds = 60;

        private const string TicketKeyPrefix = "ExtAppTicket:";

        /// <summary>
        /// Lua 脚本：GET 后立刻 DEL，保证「读取即作废」是原子的（并发兑换只有一个成功）
        /// </summary>
        private const string ConsumeScript =
            "local v = redis.call('GET', KEYS[1]) if v then redis.call('DEL', KEYS[1]) end return v";

        public ExtAppTicketService() : base(AppSettingsConfigHelper.LoginDb)
        {
        }

        /// <summary>
        /// 签发票据
        /// </summary>
        /// <param name="payload">票据载荷（应用、来源、用户、令牌）</param>
        /// <returns>base64url 票据串</returns>
        public async Task<string> IssueAsync(ExtAppTicketPayload payload)
        {
            // 32 字节随机数（256 位），base64url 编码后 43 个字符，不可预测
            var ticket = ToBase64Url(RandomNumberGenerator.GetBytes(32));
            payload.IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            payload.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(TicketTtlSeconds);

            var json = JsonSerializer.Serialize(payload);
            await RedisDb.StringSetAsync(TicketKeyPrefix + ticket, json, TimeSpan.FromSeconds(TicketTtlSeconds));

            return ticket;
        }

        /// <summary>
        /// 兑换票据：原子取出并删除，取不到（不存在 / 已用过 / 已过期）返回 null
        /// </summary>
        /// <param name="ticket">票据串</param>
        /// <returns>票据载荷，或 null</returns>
        public async Task<ExtAppTicketPayload?> ConsumeAsync(string? ticket)
        {
            if (string.IsNullOrWhiteSpace(ticket) || ticket.Length > 200)
            {
                return null;
            }

            var result = await RedisDb.ScriptEvaluateAsync(ConsumeScript, new RedisKey[] { TicketKeyPrefix + ticket });
            if (result.IsNull)
            {
                return null;
            }

            var json = (string)result!;
            ExtAppTicketPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<ExtAppTicketPayload>(json);
            }
            catch (JsonException)
            {
                return null;
            }

            if (payload is null || string.IsNullOrEmpty(payload.Token))
            {
                return null;
            }

            // 双保险：即便 Redis 的 TTL 被误改，载荷里的过期时间也拦一道
            return payload.ExpiresAt < DateTimeOffset.UtcNow ? null : payload;
        }

        /// <summary>
        /// base64url 编码（去掉填充、+ → -、/ → _）
        /// </summary>
        private static string ToBase64Url(byte[] bytes)
            => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
