using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BaseCore.PrintHost.Web;

/// <summary>
/// 校验 BaseCore 签发的 JWT（对称密钥与 Issuer/Audience 来自 <c>jwt.json</c>）。
/// </summary>
/// <remarks>
/// 只做「验签 + 过期校验 + 取 TenantId claim」，不查数据库、不查 Redis：
/// 页面可以用 <c>?token=</c>、<c>Authorization: Bearer</c> 或本机加密 Cookie 三种方式带令牌。
/// </remarks>
public sealed class PrintHostJwtValidator
{
    /// <summary>租户编码 claim（BaseCore 的 <c>TokenEnum.TenantId</c>）。</summary>
    public const string TenantIdClaim = "TenantId";

    /// <summary>平台身份 claim（BaseCore 的 <c>TokenEnum.IsPlatformUser</c>）。</summary>
    public const string PlatformUserClaim = "IsPlatformUser";

    private readonly TokenValidationParameters _parameters;
    private readonly JwtSecurityTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly ILogger<PrintHostJwtValidator> _logger;

    /// <summary>构造：读取并解析 <c>PrintHost:JwtFile</c> 指向的配置文件。</summary>
    public PrintHostJwtValidator(
        IOptions<PrintHostOptions> options,
        IHostEnvironment environment,
        ILogger<PrintHostJwtValidator> logger)
    {
        _logger = logger;
        _parameters = CreateParameters(options.Value.JwtFile, environment.ContentRootPath);
    }

    /// <summary>
    /// 按 <c>PrintHost:JwtFile</c>（相对路径按 contentRoot 解析）构造令牌校验参数。
    /// 校验器与 ASP.NET 的 JwtBearer 方案共用这一份，避免两处各写一遍、漂移出错。
    /// </summary>
    public static TokenValidationParameters CreateParameters(string? jwtFile, string? contentRoot)
    {
        var file = ResolveJwtFile(jwtFile, contentRoot);
        var settings = LoadSettings(file);

        var validation = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = settings.ValidateIssuerSigningKey,
            ValidateIssuer = settings.ValidateIssuer,
            ValidIssuer = settings.ValidIssuer,
            ValidateAudience = settings.ValidateAudience,
            ValidAudience = settings.ValidAudience,
            ValidateLifetime = settings.ValidateLifetime,
            RequireExpirationTime = settings.RequireExpirationTime,
            ClockSkew = TimeSpan.FromSeconds(Math.Max(0, settings.ClockSkew)),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };

        var keys = BuildSigningKeys(settings);
        if (keys.Count == 0)
        {
            throw new InvalidOperationException(
                $"JWT 配置缺少签名密钥：{file}（JWTSettings:IssuerSigningKey）。");
        }

        validation.IssuerSigningKeys = keys;

        // 密钥轮换：令牌头里没有 kid（Furion 不写 kid），必须允许多把公钥都参与验签，
        // 否则轮换窗口内旧令牌会被判成「签名无效」。只有 1 把钥匙时该开关无副作用。
        validation.TryAllIssuerSigningKeys = true;

        if (!string.IsNullOrWhiteSpace(settings.Algorithm))
        {
            validation.ValidAlgorithms = [settings.Algorithm.Trim()];
        }

        return validation;
    }

    /// <summary>校验令牌；失败时返回中文提示。</summary>
    public (bool Ok, ClaimsPrincipal? Principal, string? Error) Validate(string? token)
    {
        var value = Normalize(token);
        if (value.Length == 0)
        {
            return (false, null, "缺少访问令牌：请先登录，或在页面地址上带 ?token= 参数。");
        }

        try
        {
            var principal = _handler.ValidateToken(value, _parameters, out _);
            return (true, principal, null);
        }
        catch (SecurityTokenExpiredException)
        {
            return (false, null, "访问令牌已过期，请重新登录，或回到后台重新打开本页面。");
        }
        catch (SecurityTokenException ex)
        {
            _logger.LogDebug(ex, "令牌校验失败");
            return (false, null, "访问令牌无效（签名或格式不正确），请回到后台重新打开本页面。");
        }
        catch (Exception ex)
        {
            // 格式错误（如段数不对）也可能走到这里，细节只进日志，页面上只给一句中文提示
            _logger.LogWarning(ex, "令牌校验异常");
            return (false, null, "访问令牌无效（签名或格式不正确），请回到后台重新打开本页面。");
        }
    }

    /// <summary>取租户编码 claim。</summary>
    public static string? GetTenantId(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(TenantIdClaim)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>是否平台身份。</summary>
    public static bool IsPlatformUser(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(PlatformUserClaim)?.Value;
        return !string.IsNullOrWhiteSpace(value) && bool.TryParse(value, out var flag) && flag;
    }

    /// <summary>
    /// 当前身份是否拥有跨租户视角：平台身份，或租户编码就是 PLATFORM。
    /// </summary>
    public static bool HasPlatformScope(ClaimsPrincipal? principal)
    {
        if (IsPlatformUser(principal))
        {
            return true;
        }

        var tenant = GetTenantId(principal);
        return string.Equals(tenant, PrintHostOptions.DefaultPlatformTenantCode, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>去空白并剥掉 Bearer 前缀。</summary>
    public static string Normalize(string? token)
    {
        var value = (token ?? string.Empty).Trim();
        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            value = value[7..].Trim();
        }

        return value;
    }

    private static string ResolveJwtFile(string? configured, string? contentRoot)
    {
        var name = (configured ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            name = "jwt.json";
        }

        if (Path.IsPathRooted(name))
        {
            return name;
        }

        return Path.Combine(
            string.IsNullOrWhiteSpace(contentRoot) ? AppContext.BaseDirectory : contentRoot,
            name);
    }

    private static JwtSettings LoadSettings(string file)
    {
        if (!File.Exists(file))
        {
            throw new FileNotFoundException(
                $"找不到 JWT 配置文件：{file}。请把 BaseCore.Core/jwt.json 放到 PrintHost 程序目录（或在 PrintHost:JwtFile 里指定路径）。",
                file);
        }

        var json = File.ReadAllText(file, Encoding.UTF8);
        var model = JsonSerializer.Deserialize<JwtSettingsFile>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });

        return model?.JWTSettings
               ?? throw new InvalidOperationException($"JWT 配置文件缺少 JWTSettings 节：{file}");
    }

    private static List<SecurityKey> BuildSigningKeys(JwtSettings settings)
    {
        var keys = new List<SecurityKey>();
        var algorithm = (settings.Algorithm ?? "HS256").Trim();
        var symmetric = algorithm.StartsWith("HS", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(settings.IssuerSigningKey))
        {
            // 当前签发公钥用配置里的 Kid；没配就按内容派生，和 BaseCore 的 JWKS 口径一致
            keys.Add(CreateKey(settings.IssuerSigningKey.Trim(), symmetric, settings.Kid));
        }

        if (settings.RsaPublicKeys is { Length: > 0 })
        {
            // 轮换过渡期的旧公钥：一律按内容派生 kid（配置里只有一个 Kid，不能套给多把钥匙，
            // 否则 BaseCore 的 JWKS 会按 kid 去重、把旧公钥丢掉）
            foreach (var pem in settings.RsaPublicKeys)
            {
                if (!string.IsNullOrWhiteSpace(pem))
                {
                    keys.Add(CreateKey(pem.Trim(), symmetric: false, kid: null));
                }
            }
        }

        return keys;
    }

    private static SecurityKey CreateKey(string material, bool symmetric, string? kid)
    {
        if (symmetric)
        {
            var symmetricKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(material));
            if (!string.IsNullOrWhiteSpace(kid))
            {
                symmetricKey.KeyId = kid;
            }

            return symmetricKey;
        }

        var rsa = RSA.Create();
        rsa.ImportFromPem(material);
        return new RsaSecurityKey(rsa) { KeyId = string.IsNullOrWhiteSpace(kid) ? DeriveKid(material) : kid };
    }

    /// <summary>按公钥内容派生 kid（与 BaseCore.Core/Security/JwtKeyProvider 的算法一致）</summary>
    private static string DeriveKid(string pem)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(pem.Trim()));
        return "k-" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private sealed class JwtSettingsFile
    {
        public JwtSettings? JWTSettings { get; set; }
    }

    private sealed class JwtSettings
    {
        public bool ValidateIssuerSigningKey { get; set; } = true;

        public string? IssuerSigningKey { get; set; }

        public bool ValidateIssuer { get; set; } = true;

        public string? ValidIssuer { get; set; }

        public bool ValidateAudience { get; set; } = true;

        public string? ValidAudience { get; set; }

        public bool ValidateLifetime { get; set; } = true;

        public bool RequireExpirationTime { get; set; } = true;

        public int ClockSkew { get; set; } = 10;

        public string? Algorithm { get; set; }

        /// <summary>当前签发公钥的 kid（与 BaseCore 的 <c>JWTSettings:Kid</c> 保持一致）</summary>
        public string? Kid { get; set; }

        /// <summary>轮换过渡期额外受信的公钥（PEM），每把按内容派生 kid</summary>
        public string[]? RsaPublicKeys { get; set; }
    }
}
