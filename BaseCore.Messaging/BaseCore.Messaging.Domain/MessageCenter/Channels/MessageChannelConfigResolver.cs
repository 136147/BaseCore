using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 渠道配置解析：平台配置（<c>TenantId = PLATFORM</c>）兜底，租户配置覆盖平台配置。
/// </summary>
/// <remarks>
/// 数据都在 <c>SYS_MESSAGE_CHANNEL</c>（<c>BaseCode</c>）：<c>Code</c> 固定 <c>msg.channel.{channel}</c>，
/// 平台行与租户行同 Code 不同 TenantId；<see cref="SysMessageChannel.ConfigJson"/> 存 <see cref="MessageChannelConfig"/>。
/// </remarks>
public static class MessageChannelConfigResolver
{
    /// <summary>平台配置行所属租户。</summary>
    public const string PlatformTenant = "PLATFORM";

    /// <summary>渠道配置行的编码前缀。</summary>
    public const string CodePrefix = "msg.channel.";

    /// <summary>渠道配置行编码。</summary>
    public static string CodeOf(MessageChannelType channel) => $"{CodePrefix}{(int)channel}";

    /// <summary>
    /// 解析渠道配置。租户行存在时与平台行**逐字段合并**（租户填了的覆盖平台，空的沿用平台），
    /// 这样平台只需要维护一份默认 SMTP/机器人地址，租户只覆盖自己关心的几项。
    /// </summary>
    /// <returns>是否启用 + 合并后的配置（渠道从没配置过时返回默认实例、Enabled=false）。</returns>
    public static async Task<(bool Enabled, MessageChannelConfig Config)> ResolveAsync(
        ISqlSugarClient db,
        string tenantId,
        MessageChannelType channel,
        CancellationToken cancellationToken = default)
    {
        var code = CodeOf(channel);
        var rows = await DbScope.IgnoreAllFilters(db.Queryable<SysMessageChannel>())
            .Where(x => x.Code == code && !x.IsDeleted && (x.TenantId == PlatformTenant || x.TenantId == tenantId))
            .ToListAsync(cancellationToken);

        var platform = rows.FirstOrDefault(x => x.TenantId == PlatformTenant);
        var tenant = string.IsNullOrWhiteSpace(tenantId) || tenantId == PlatformTenant
            ? null
            : rows.FirstOrDefault(x => x.TenantId == tenantId);

        if (platform is null && tenant is null)
        {
            return (false, new MessageChannelConfig());
        }

        var config = new MessageChannelConfig();
        if (platform is not null)
        {
            Merge(config, Deserialize(platform.ConfigJson));
        }

        if (tenant is not null)
        {
            Merge(config, Deserialize(tenant.ConfigJson));
        }

        // 启用状态：租户行存在就以租户行为准，否则看平台行。
        return ((tenant ?? platform)!.IsEnabled, config);
    }

    /// <summary>把 JSON 反序列化成配置（坏 JSON 当作空配置，不让一条脏配置拖死整个渠道）。</summary>
    public static MessageChannelConfig Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MessageChannelConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<MessageChannelConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? new MessageChannelConfig();
        }
        catch (JsonException)
        {
            return new MessageChannelConfig();
        }
    }

    /// <summary>序列化配置。</summary>
    public static string Serialize(MessageChannelConfig config)
        => JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = false });

    private static void Merge(MessageChannelConfig target, MessageChannelConfig source)
    {
        if (source is null)
        {
            return;
        }

        target.WebhookUrl = Pick(source.WebhookUrl, target.WebhookUrl);
        target.Secret = Pick(source.Secret, target.Secret);
        target.ApiUrl = Pick(source.ApiUrl, target.ApiUrl);
        target.AppId = Pick(source.AppId, target.AppId);
        target.AppSecret = Pick(source.AppSecret, target.AppSecret);
        target.CorpId = Pick(source.CorpId, target.CorpId);
        target.CorpSecret = Pick(source.CorpSecret, target.CorpSecret);
        target.AgentId = Pick(source.AgentId, target.AgentId);
        target.SmsToken = Pick(source.SmsToken, target.SmsToken);
        target.SmtpHost = Pick(source.SmtpHost, target.SmtpHost);
        target.SmtpPort = source.SmtpPort > 0 ? source.SmtpPort : target.SmtpPort;
        target.SmtpUser = Pick(source.SmtpUser, target.SmtpUser);
        target.SmtpPassword = Pick(source.SmtpPassword, target.SmtpPassword);
        target.From = Pick(source.From, target.From);
        target.FromName = Pick(source.FromName, target.FromName);
        target.UseSsl = source.UseSsl;
        target.AdminEmail = Pick(source.AdminEmail, target.AdminEmail);
    }

    private static string? Pick(string? value, string? fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;
}
