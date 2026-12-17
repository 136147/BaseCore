using System;
using System.Linq;
using System.Threading.Tasks;
using BaseCore.DBCore;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.Method;

namespace BaseCore.Biz.Domain.Service.Search;

/// <summary>
/// Elasticsearch 的运行时设置：**以库里的系统配置为准**，appsettings 只当「没有配过时的备用默认值」。
/// </summary>
/// <remarks>
/// 为什么不再只读 appsettings：用户明确要求「做成系统配置，平台配置里面修改启用和地址等，配置文件只是一个备用」——
/// 改 appsettings 要重启宿主，而 ES 地址/索引名/开关属于运维随时要动的东西。
/// 存储仍是 SYS_CONFIG 的平台行（TenantId = PLATFORM），与登录验证码、AI 助手同一套约定，不新增表。
/// </remarks>
public sealed class ElasticsearchSettings
{
    /// <summary>总开关：关掉后所有 ES 调用立刻返回「未启用」，不去连端口。</summary>
    public bool Enabled { get; set; }

    /// <summary>节点地址，如 http://127.0.0.1:9200（可带 Basic 认证）。</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>默认索引名。</summary>
    public string IndexName { get; set; } = string.Empty;

    /// <summary>Basic 认证用户名（ES 关闭安全认证时留空）。</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Basic 认证口令（界面只回显打码值，留空表示不修改）。</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>单次请求超时（秒）。</summary>
    public int TimeoutSeconds { get; set; }

    /// <summary>检索默认每页条数。</summary>
    public int PageSize { get; set; }

    /// <summary>补齐缺省值：地址/索引名等空着就回落到 appsettings（备用配置）。</summary>
    public ElasticsearchSettings WithDefaults() => new()
    {
        Enabled = Enabled,
        Url = string.IsNullOrWhiteSpace(Url) ? AppSettingsConfigHelper.EsUrl.Trim() : Url.Trim(),
        IndexName = string.IsNullOrWhiteSpace(IndexName) ? AppSettingsConfigHelper.EsIndexName : IndexName.Trim(),
        Username = Username?.Trim() ?? string.Empty,
        Password = Password ?? string.Empty,
        TimeoutSeconds = TimeoutSeconds <= 0
            ? AppSettingsConfigHelper.EsTimeoutSeconds
            : Math.Clamp(TimeoutSeconds, 1, 120),
        PageSize = PageSize <= 0
            ? AppSettingsConfigHelper.EsDefaultPageSize
            : Math.Clamp(PageSize, 1, 200)
    };

    /// <summary>客户端的复用键：这些项一变就要重建客户端（连接池是按地址/认证建的）。</summary>
    public string Signature => string.Join('|', Url, IndexName, Username, Password, TimeoutSeconds);
}

/// <summary>
/// Elasticsearch 设置的存取：平台级单行配置写在 SYS_CONFIG 的平台行（TenantId = PLATFORM）。
/// </summary>
/// <remarks>
/// 读：先按 appsettings 的备用值铺底，再用库里的行覆盖 —— 所以老部署（只有 appsettings）行为不变，
/// 一旦在「平台配置」里保存过，就以库里的为准。
/// 写：口令留空表示不修改（界面永远只回显打码值，免得「没填」把真口令覆盖成空）。
/// SYS_CONFIG.Code 宽 20、Value 宽 100，超长直接拒绝，别等数据库报 22001。
/// </remarks>
public sealed class ElasticsearchSettingsStore(ISqlSugarClient db)
{
    /// <summary>平台行的租户编码占位值（与 AiSettingsStore.PlatformScope 同一口径）。</summary>
    public const string PlatformScope = "PLATFORM";

    public const string EnabledCode = "es.enabled";
    public const string UrlCode = "es.url";
    public const string IndexNameCode = "es.indexName";
    public const string UsernameCode = "es.username";
    public const string PasswordCode = "es.password";
    public const string TimeoutCode = "es.timeoutSeconds";
    public const string PageSizeCode = "es.pageSize";

    /// <summary>SYS_CONFIG.Value 的列宽。</summary>
    public const int MaxValueLength = 100;

    /// <summary>保存时口令是否留空（留空 = 沿用原值）。</summary>
    public const string MaskedHint = "******";

    public async Task<ElasticsearchSettings> LoadAsync()
    {
        var rows = await db.Queryable<SysConfig>()
            .ForPlatform()
            .Where(x => !x.IsDeleted && x.TenantId == PlatformScope)
            .Where(x => x.Code == EnabledCode || x.Code == UrlCode || x.Code == IndexNameCode
                        || x.Code == UsernameCode || x.Code == PasswordCode
                        || x.Code == TimeoutCode || x.Code == PageSizeCode)
            .ToListAsync();

        string? ValueOf(string code) => rows.FirstOrDefault(x => x.Code == code)?.Value;

        var enabledValue = ValueOf(EnabledCode);
        var settings = new ElasticsearchSettings
        {
            // 没存过（或存的值不合法）就沿用 appsettings 的开关，配置文件仍然有兜底作用
            Enabled = bool.TryParse(enabledValue, out var enabled) ? enabled : AppSettingsConfigHelper.EsEnabled,
            Url = ValueOf(UrlCode) ?? string.Empty,
            IndexName = ValueOf(IndexNameCode) ?? string.Empty,
            Username = ValueOf(UsernameCode) ?? string.Empty,
            Password = ValueOf(PasswordCode) ?? AppSettingsConfigHelper.EsPassword ?? string.Empty,
            TimeoutSeconds = int.TryParse(ValueOf(TimeoutCode), out var timeout) ? timeout : 0,
            PageSize = int.TryParse(ValueOf(PageSizeCode), out var pageSize) ? pageSize : 0
        };

        return settings.WithDefaults();
    }

    /// <summary>口令是否已配置（界面据此决定显示「已配置」还是「未配置」，不回显明文）。</summary>
    public static bool HasPassword(ElasticsearchSettings settings) => !string.IsNullOrWhiteSpace(settings.Password);

    public async Task SaveAsync(ElasticsearchSettings settings)
    {
        settings = settings.WithDefaults();

        await UpsertAsync(EnabledCode, "ES 开关", settings.Enabled ? "true" : "false");
        await UpsertAsync(UrlCode, "ES 地址", settings.Url);
        await UpsertAsync(IndexNameCode, "ES 索引名", settings.IndexName);
        await UpsertAsync(UsernameCode, "ES 用户名", settings.Username);

        // 口令留空（或界面回显的掩码原样提交）= 不修改
        if (!string.IsNullOrWhiteSpace(settings.Password)
            && !string.Equals(settings.Password, MaskedHint, StringComparison.Ordinal))
        {
            await UpsertAsync(PasswordCode, "ES 口令", settings.Password);
        }

        await UpsertAsync(TimeoutCode, "ES 超时秒", settings.TimeoutSeconds.ToString());
        await UpsertAsync(PageSizeCode, "ES 分页条数", settings.PageSize.ToString());
    }

    /// <summary>
    /// 写一行平台配置。**不要写 Att1/Att2**：BaseModel 里这两列是 varchar(10)，
    /// 塞说明文案会 22001；含义靠 Name 表达。
    /// </summary>
    private async Task UpsertAsync(string code, string name, string value)
    {
        value ??= string.Empty;
        if (value.Length > MaxValueLength)
        {
            throw new InvalidOperationException($"配置项 {code} 的值超过 {MaxValueLength} 字符，无法保存。");
        }

        var row = await db.Queryable<SysConfig>()
            .ForPlatform()
            .Where(x => !x.IsDeleted && x.TenantId == PlatformScope && x.Code == code)
            .FirstAsync();

        var now = DateTime.Now;
        var userId = HttpContextHelper.UserId;

        if (row is null)
        {
            await db.Insertable(new SysConfig
            {
                Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                Code = code,
                Name = name,
                Value = value,
                TenantId = PlatformScope,
                OrgId = 1,
                IsDeleted = false,
                IsEnabled = true,
                CreatedId = userId > 0 ? userId : 1,
                CreatedTime = now
            }).ExecuteCommandAsync();
            return;
        }

        row.Value = value;
        row.Name = name;
        row.IsDeleted = false;
        row.UpdatedId = userId;
        row.UpdatedTime = now;
        await db.Updateable(row)
            .UpdateColumns(x => new { x.Value, x.Name, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
            .ExecuteCommandAsync();
    }
}
