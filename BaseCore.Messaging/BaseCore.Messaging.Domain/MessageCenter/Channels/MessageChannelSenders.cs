using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 渠道发送器工厂：所有 <see cref="IMessageChannelSender"/> 实现由 DI 注入，按 <see cref="IMessageChannelSender.Channel"/> 索引。
/// 新增渠道只需新增一个实现并注册为 <see cref="IMessageChannelSender"/>，不用改消费者与分发逻辑。
/// </summary>
public sealed class MessageChannelFactory : IMessageChannelFactory
{
    private readonly Dictionary<MessageChannelType, IMessageChannelSender> _senders;

    /// <summary>构造。</summary>
    public MessageChannelFactory(IEnumerable<IMessageChannelSender> senders)
    {
        _senders = senders
            .GroupBy(x => x.Channel)
            .ToDictionary(g => g.Key, g => g.First());
    }

    /// <inheritdoc />
    public IMessageChannelSender? Get(MessageChannelType channel)
        => _senders.TryGetValue(channel, out var sender) ? sender : null;
}

/// <summary>站内信：消息行已由分发消费者写入 SYS_MESSAGE，本渠道只负责「已投递」语义。</summary>
public sealed class InternalMessageSender : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.Internal;

    /// <inheritdoc />
    public Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(MessageSendOutcome.Ok(context.MessageId.ToString()));
}

/// <summary>企业微信群机器人 / 企业应用消息。</summary>
public sealed class WeComMessageSender(
    IHttpClientFactory httpClientFactory,
    MessageChannelTokenCache tokenCache,
    ILogger<WeComMessageSender> logger) : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.WeCom;

    /// <inheritdoc />
    public async Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
    {
        var config = context.Config;
        var content = MessageCenterText.Combine(context);

        // 群机器人：最简单、最常用；配置了 WebhookUrl 就走它。
        if (!string.IsNullOrWhiteSpace(config.WebhookUrl))
        {
            var body = new
            {
                msgtype = "text",
                text = new { content }
            };
            return await MessageCenterHttp.PostJsonAsync(
                httpClientFactory, config.WebhookUrl!, JsonSerializer.Serialize(body), logger, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(config.CorpId) || string.IsNullOrWhiteSpace(config.CorpSecret) || string.IsNullOrWhiteSpace(config.AgentId))
        {
            return MessageSendOutcome.Fail("企业微信渠道未配置 WebhookUrl 或 CorpId/CorpSecret/AgentId。");
        }

        var token = await tokenCache.GetOrCreateAsync(
            context.TenantId,
            Channel,
            config.CorpId!,
            async ct =>
            {
                var url = $"https://qyapi.weixin.qq.com/cgi-bin/gettoken?corpid={Uri.EscapeDataString(config.CorpId!)}&corpsecret={Uri.EscapeDataString(config.CorpSecret!)}";
                var response = await httpClientFactory.CreateClient(MessageCenterHttp.ClientName).GetStringAsync(url, ct);
                using var document = JsonDocument.Parse(response);
                var root = document.RootElement;
                var errCode = root.TryGetProperty("errcode", out var code) ? code.GetInt32() : 0;
                if (errCode != 0)
                {
                    throw new InvalidOperationException($"企业微信 gettoken 失败：{root.GetProperty("errmsg").GetString()}");
                }

                return (root.GetProperty("access_token").GetString(), root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 7200);
            },
            cancellationToken);

        if (string.IsNullOrWhiteSpace(token))
        {
            return MessageSendOutcome.Fail("企业微信 access_token 获取失败。");
        }

        var sendUrl = $"https://qyapi.weixin.qq.com/cgi-bin/message/send?access_token={Uri.EscapeDataString(token)}";
        var sendBody = new
        {
            touser = string.IsNullOrWhiteSpace(context.ReceiverAddress) ? "@all" : context.ReceiverAddress,
            msgtype = "text",
            agentid = int.TryParse(config.AgentId, out var agentId) ? agentId : 0,
            text = new { content },
            safe = 0
        };
        return await MessageCenterHttp.PostJsonAsync(
            httpClientFactory, sendUrl, JsonSerializer.Serialize(sendBody), logger, cancellationToken);
    }
}

/// <summary>飞书群机器人 / 应用消息。</summary>
public sealed class FeishuMessageSender(
    IHttpClientFactory httpClientFactory,
    MessageChannelTokenCache tokenCache,
    ILogger<FeishuMessageSender> logger) : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.Feishu;

    /// <inheritdoc />
    public async Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
    {
        var config = context.Config;
        var content = MessageCenterText.Combine(context);

        if (!string.IsNullOrWhiteSpace(config.WebhookUrl))
        {
            object body = new { msg_type = "text", content = new { text = content } };
            if (!string.IsNullOrWhiteSpace(config.Secret))
            {
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var sign = MessageCenterCrypto.HmacSha256Base64(config.Secret!, timestamp + "\n" + config.Secret!);
                body = new { timestamp, sign, msg_type = "text", content = new { text = content } };
            }

            return await MessageCenterHttp.PostJsonAsync(
                httpClientFactory, config.WebhookUrl!, JsonSerializer.Serialize(body), logger, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(config.AppId) || string.IsNullOrWhiteSpace(config.AppSecret))
        {
            return MessageSendOutcome.Fail("飞书渠道未配置 WebhookUrl 或 AppId/AppSecret。");
        }

        var token = await tokenCache.GetOrCreateAsync(
            context.TenantId,
            Channel,
            config.AppId!,
            async ct =>
            {
                var body = JsonSerializer.Serialize(new { app_id = config.AppId, app_secret = config.AppSecret });
                var response = await MessageCenterHttp.PostJsonRawAsync(
                    httpClientFactory, "https://open.feishu.cn/open-apis/auth/v3/tenant_access_token/internal", body, logger, ct);
                using var document = JsonDocument.Parse(response);
                var root = document.RootElement;
                var code = root.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
                if (code != 0)
                {
                    throw new InvalidOperationException($"飞书 tenant_access_token 失败：{root.GetProperty("msg").GetString()}");
                }

                return (root.GetProperty("tenant_access_token").GetString(), root.TryGetProperty("expire", out var exp) ? exp.GetInt32() : 7200);
            },
            cancellationToken);

        if (string.IsNullOrWhiteSpace(token))
        {
            return MessageSendOutcome.Fail("飞书 tenant_access_token 获取失败。");
        }

        if (string.IsNullOrWhiteSpace(context.ReceiverAddress))
        {
            return MessageSendOutcome.Fail("飞书应用消息需要接收人 open_id（用户资料里未配置）。");
        }

        var url = "https://open.feishu.cn/open-apis/im/v1/messages?receive_id_type=open_id";
        var sendBody = JsonSerializer.Serialize(new
        {
            receive_id = context.ReceiverAddress,
            msg_type = "text",
            content = JsonSerializer.Serialize(new { text = content })
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(sendBody, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        using var response = await httpClientFactory.CreateClient(MessageCenterHttp.ClientName).SendAsync(request, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return MessageSendOutcome.Fail($"飞书接口 {(int)response.StatusCode}：{Truncate(payload)}");
        }

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var code = root.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
        if (code != 0)
        {
            return MessageSendOutcome.Fail($"飞书接口返回错误：{root.GetProperty("msg").GetString()}");
        }

        return MessageSendOutcome.Ok(root.TryGetProperty("data", out var data) && data.TryGetProperty("message_id", out var mid) ? mid.GetString() : null);
    }

    private static string Truncate(string? text) => string.IsNullOrEmpty(text) ? string.Empty : (text.Length > 300 ? text[..300] : text);
}

/// <summary>钉钉群机器人 / 工作通知。</summary>
public sealed class DingTalkMessageSender(
    IHttpClientFactory httpClientFactory,
    MessageChannelTokenCache tokenCache,
    ILogger<DingTalkMessageSender> logger) : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.DingTalk;

    /// <inheritdoc />
    public async Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
    {
        var config = context.Config;
        var content = MessageCenterText.Combine(context);

        if (!string.IsNullOrWhiteSpace(config.WebhookUrl))
        {
            var url = config.WebhookUrl!;
            if (!string.IsNullOrWhiteSpace(config.Secret))
            {
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
                var sign = MessageCenterCrypto.HmacSha256Base64(config.Secret!, timestamp + "\n" + config.Secret!);
                url += (url.Contains('?') ? "&" : "?") + $"timestamp={timestamp}&sign={Uri.EscapeDataString(sign)}";
            }

            var body = new
            {
                msgtype = "text",
                text = new { content }
            };
            return await MessageCenterHttp.PostJsonAsync(httpClientFactory, url, JsonSerializer.Serialize(body), logger, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(config.AppId) || string.IsNullOrWhiteSpace(config.AppSecret))
        {
            return MessageSendOutcome.Fail("钉钉渠道未配置 WebhookUrl 或 AppId/AppSecret。");
        }

        if (string.IsNullOrWhiteSpace(context.ReceiverAddress))
        {
            return MessageSendOutcome.Fail("钉钉工作通知需要接收人 userid（用户资料里未配置）。");
        }

        var token = await tokenCache.GetOrCreateAsync(
            context.TenantId,
            Channel,
            config.AppId!,
            async ct =>
            {
                var body = JsonSerializer.Serialize(new { appKey = config.AppId, appSecret = config.AppSecret });
                var response = await MessageCenterHttp.PostJsonRawAsync(
                    httpClientFactory, "https://api.dingtalk.com/v1.0/oauth2/accessToken", body, logger, ct);
                using var document = JsonDocument.Parse(response);
                var root = document.RootElement;
                return (root.TryGetProperty("accessToken", out var at) ? at.GetString() : null,
                    root.TryGetProperty("expireIn", out var exp) ? exp.GetInt32() : 7200);
            },
            cancellationToken);

        if (string.IsNullOrWhiteSpace(token))
        {
            return MessageSendOutcome.Fail("钉钉 accessToken 获取失败。");
        }

        var sendBody = JsonSerializer.Serialize(new
        {
            robotCode = config.AppId,
            userIds = new[] { context.ReceiverAddress },
            msgKey = "sampleText",
            msgParam = JsonSerializer.Serialize(new { content })
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.dingtalk.com/v1.0/robot/oToMessages/batchSend")
        {
            Content = new StringContent(sendBody, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("x-acs-dingtalk-access-token", token);
        using var response = await httpClientFactory.CreateClient(MessageCenterHttp.ClientName).SendAsync(request, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return MessageSendOutcome.Fail($"钉钉接口 {(int)response.StatusCode}：{payload}");
        }

        return MessageSendOutcome.Ok();
    }
}

/// <summary>短信：通用 HTTP 网关（地址、令牌由渠道配置提供）。</summary>
public sealed class SmsMessageSender(
    IHttpClientFactory httpClientFactory,
    ILogger<SmsMessageSender> logger) : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.Sms;

    /// <inheritdoc />
    public async Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(context.ReceiverAddress))
        {
            return MessageSendOutcome.Fail("用户未配置手机号。");
        }

        if (string.IsNullOrWhiteSpace(context.Config.ApiUrl))
        {
            return MessageSendOutcome.Fail("短信渠道未配置网关地址（ApiUrl）。");
        }

        var body = JsonSerializer.Serialize(new
        {
            phone = context.ReceiverAddress,
            content = MessageCenterText.Combine(context),
            token = context.Config.SmsToken
        });

        var json = await MessageCenterHttp.PostJsonRawAsync(httpClientFactory, context.Config.ApiUrl!, body, logger, cancellationToken);
        return MessageSendOutcome.Ok(json.Length > 200 ? json[..200] : json);
    }
}

/// <summary>邮件：SMTP 直发。</summary>
public sealed class EmailMessageSender(ILogger<EmailMessageSender> logger) : IMessageChannelSender
{
    /// <inheritdoc />
    public MessageChannelType Channel => MessageChannelType.Email;

    /// <inheritdoc />
    public async Task<MessageSendOutcome> SendAsync(MessageSendContext context, CancellationToken cancellationToken = default)
    {
        var config = context.Config;
        if (string.IsNullOrWhiteSpace(context.ReceiverAddress) || !MailAddress.TryCreate(context.ReceiverAddress, out var to))
        {
            return MessageSendOutcome.Fail("用户未配置有效邮箱。");
        }

        if (string.IsNullOrWhiteSpace(config.SmtpHost) || string.IsNullOrWhiteSpace(config.SmtpUser))
        {
            return MessageSendOutcome.Fail("邮件渠道未配置 SMTP 主机或账号。");
        }

        try
        {
            var from = string.IsNullOrWhiteSpace(config.From) ? config.SmtpUser! : config.From!;
            // 标题已在 Subject 里（含「【系统名称】」前缀），正文不再重复一遍，直接写内容 + 署名。
            var body = string.IsNullOrWhiteSpace(context.Content) ? MessageCenterText.Combine(context) : context.Content!;
            using var message = new MailMessage
            {
                From = new MailAddress(from, string.IsNullOrWhiteSpace(config.FromName) ? from : config.FromName),
                Subject = context.Title,
                Body = body,
                IsBodyHtml = false
            };
            message.To.Add(to);

            // System.Net.Mail.SmtpClient 只支持 STARTTLS：465 是「隐式 TLS」端口，明文连上去会被服务端直接断开
            // （表现为 Failure sending mail / net_io_connectionclosed），所以配置成 465 时改用 587。
            var port = config.SmtpPort <= 0 ? (config.UseSsl ? 587 : 25) : config.SmtpPort;
            if (config.UseSsl && port == 465)
            {
                logger.LogWarning("[MessageCenter] 邮件渠道端口 465 为隐式 TLS 端口，System.Net.Mail 只支持 STARTTLS，本次改用 587 发送；若服务端仅开放 465 请换用支持隐式 TLS 的 SMTP 网关。");
                port = 587;
            }

            using var client = new SmtpClient(config.SmtpHost, port)
            {
                EnableSsl = config.UseSsl,
                Timeout = 30000,
                Credentials = new NetworkCredential(config.SmtpUser, config.SmtpPassword)
            };
            await client.SendMailAsync(message, cancellationToken);
            return MessageSendOutcome.Ok($"{to.Address}（{config.SmtpHost}:{port}）");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[MessageCenter] 邮件发送失败：{Address}", context.ReceiverAddress);
            return MessageSendOutcome.Fail(Describe(ex));
        }
    }

    /// <summary>把异常链拼成一行：只回 ex.Message 时会丢掉真正的原因（内层只有「Failure sending mail.」）。</summary>
    private static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message) && !parts.Contains(current.Message))
            {
                parts.Add(current.Message.Trim());
            }
        }

        return parts.Count == 0 ? ex.GetType().Name : string.Join(" → ", parts);
    }
}

/// <summary>HTTP 发送与签名的小工具，避免各渠道实现各写一套。</summary>
internal static class MessageCenterHttp
{
    public const string ClientName = "BaseCore.MessageCenter";

    public static async Task<MessageSendOutcome> PostJsonAsync(
        IHttpClientFactory factory,
        string url,
        string json,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = await PostJsonRawAsync(factory, url, json, logger, cancellationToken);
            if (TryReadChannelError(payload, out var error))
            {
                return MessageSendOutcome.Fail(error);
            }

            return MessageSendOutcome.Ok(payload.Length > 200 ? payload[..200] : payload);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[MessageCenter] 调用渠道接口失败：{Url}", url);
            return MessageSendOutcome.Fail(ex.Message);
        }
    }

    public static async Task<string> PostJsonRawAsync(
        IHttpClientFactory factory,
        string url,
        string json,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await factory.CreateClient(ClientName).PostAsync(url, content, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}：{(payload.Length > 300 ? payload[..300] : payload)}");
        }

        return payload;
    }

    /// <summary>识别企微/钉钉/飞书成功信封里的业务错误码（HTTP 200 也可能失败）。</summary>
    private static bool TryReadChannelError(string payload, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(payload) || payload[0] != '{')
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            foreach (var key in new[] { "errcode", "code", "StatusCode" })
            {
                if (!root.TryGetProperty(key, out var code))
                {
                    continue;
                }

                var value = code.ValueKind == JsonValueKind.Number ? code.GetInt32() : (int.TryParse(code.GetString(), out var parsed) ? parsed : 0);
                if (value == 0)
                {
                    return false;
                }

                error = $"渠道返回错误码 {value}：{(root.TryGetProperty("errmsg", out var msg) ? msg.GetString() : root.TryGetProperty("msg", out var m2) ? m2.GetString() : payload)}";
                return true;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }
}

/// <summary>消息正文拼装 / 常用加密。</summary>
internal static class MessageCenterText
{
    public static string Combine(MessageSendContext context)
    {
        var content = string.IsNullOrWhiteSpace(context.Content) ? context.Title : context.Content!;
        return string.IsNullOrWhiteSpace(context.Title) || content.StartsWith(context.Title, StringComparison.Ordinal)
            ? content
            : context.Title + "\n\n" + content;
    }
}

internal static class MessageCenterCrypto
{
    public static string HmacSha256Base64(string secret, string data)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }
}
