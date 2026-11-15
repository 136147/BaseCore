using System.Collections.Concurrent;
using System.Text;
using BaseCore;
using LogHelper;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 系统署名（品牌名称 / 页脚）：给「出了系统的」渠道补上「这条消息来自哪个系统」。
/// </summary>
/// <remarks>
/// <para>站内信在本系统里读，标题写清楚事情就够了；邮件、短信、企业微信、飞书、钉钉的收件人在自己的
/// 邮箱/手机/群里只看到「有要审核的新增租户 xxx」，根本不知道是哪个系统发来的，所以统一在这里
/// 给标题加 <c>【系统名称】</c> 前缀、给正文加「本消息由 XXX 自动发送」的署名与页脚。</para>
/// <para>系统名称来自「平台配置 → 界面品牌」的 <c>SYS_BRANDING</c>：优先本租户那一行（Scope=1），
/// 没有就用平台行（Scope=0），再没有才用 appsettings 的 <c>Ui:Title</c>。结果缓存 60 秒，
/// 避免每条消息都查一次库。</para>
/// </remarks>
public static class MessageCenterBranding
{
    private const string PlatformTenant = "PLATFORM";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private static readonly ConcurrentDictionary<string, (string Name, string Footer, DateTime At)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取系统名称与页脚（tenantId 为空或 PLATFORM 时用平台品牌）。</summary>
    public static async Task<(string Name, string Footer)> ResolveAsync(
        ISqlSugarClient db,
        string? tenantId,
        CancellationToken cancellationToken = default)
    {
        var key = string.IsNullOrWhiteSpace(tenantId) ? PlatformTenant : tenantId.Trim();
        if (Cache.TryGetValue(key, out var cached) && DateTime.Now - cached.At < CacheTtl)
        {
            return (cached.Name, cached.Footer);
        }

        string name;
        string footer;
        try
        {
            // 品牌表是全局数据：消费者没有租户上下文，必须显式清掉租户过滤器再按 TenantId 自己匹配。
            var rows = await db.Queryable<SysBranding>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && (x.Scope == BrandingScope.Platform
                                             || (x.Scope == BrandingScope.Tenant && x.TenantId == key)))
                .OrderBy(x => x.Scope)
                .ToListAsync(cancellationToken);

            var platform = rows.FirstOrDefault(x => x.Scope == BrandingScope.Platform);
            var tenant = rows.FirstOrDefault(x => x.Scope == BrandingScope.Tenant);

            name = FirstText(tenant?.Title, platform?.Title, AppSettingsConfigHelper.UiTitle);
            footer = FirstText(tenant?.Footer, platform?.Footer, AppSettingsConfigHelper.UiFooter) ?? string.Empty;
        }
        catch (Exception ex)
        {
            // 读不到品牌不影响发消息，退化成 appsettings 里的界面名称。
            LogSaveHelper.LogSaveError(ex, "[降级] 读取系统品牌失败，消息署名改用默认界面名称");
            name = AppSettingsConfigHelper.UiTitle;
            footer = AppSettingsConfigHelper.UiFooter ?? string.Empty;
        }

        Cache[key] = (name, footer, DateTime.Now);
        return (name, footer);
    }

    /// <summary>标题加「【系统名称】」前缀（已经有方括号前缀的不重复加）。</summary>
    public static string DecorateTitle(string name, string? title)
    {
        var text = string.IsNullOrWhiteSpace(title) ? "系统通知" : title.Trim();
        if (string.IsNullOrWhiteSpace(name) || text.StartsWith('【'))
        {
            return text;
        }

        return $"【{name}】{text}";
    }

    /// <summary>
    /// 正文补署名：正文 + 空行 + 「—— 本消息由「系统名称」自动发送，请登录后台查看并处理，请勿直接回复。」+ 页脚。
    /// </summary>
    /// <param name="name">系统名称。</param>
    /// <param name="footer">页脚（品牌配置里的版权/联系方式，空则不加）。</param>
    /// <param name="content">原正文。</param>
    /// <param name="isEmail">邮件才提示「请勿直接回复」。</param>
    /// <param name="hasLink">消息带跳转地址时提示「登录后台查看并处理」。</param>
    public static string DecorateContent(string name, string? footer, string? content, bool isEmail, bool hasLink)
    {
        var body = content?.TrimEnd() ?? string.Empty;
        var builder = new StringBuilder();
        if (body.Length > 0)
        {
            builder.Append(body).Append('\n').Append('\n');
        }

        builder.Append("—— 本消息由「").Append(string.IsNullOrWhiteSpace(name) ? "系统" : name).Append("」自动发送");
        if (hasLink)
        {
            builder.Append("，请登录后台查看并处理");
        }

        if (isEmail)
        {
            builder.Append("，请勿直接回复");
        }

        builder.Append('。');

        if (!string.IsNullOrWhiteSpace(footer))
        {
            builder.Append('\n').Append(footer.Trim());
        }

        return builder.ToString();
    }

    private static string FirstText(params string?[] values)
        => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? string.Empty;
}
