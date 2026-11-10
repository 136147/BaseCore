using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore.Core.Security
{
    /// <summary>
    /// JWT 非对称密钥与 JWKS 发布（S1-6）
    /// </summary>
    /// <remarks>
    /// 现状：<c>jwt.json</c> 里是 HS256 对称密钥，所有服务共享同一个字符串。
    /// 后果是：任何拿到该字符串的服务（含只读服务、测试环境）都能签发全权令牌；
    /// 换密钥必须全量重启、没有轮换窗口、也没有 <c>kid</c> 可供下游区分新旧密钥。
    /// <para>
    /// 这里补齐三件事，且<b>默认不改变现有部署</b>（仍是 HS256）：
    /// <list type="number">
    /// <item><description>按 <c>JWTSettings:Algorithm</c>（RS256/PS256/ES256…）走非对称校验；
    /// Furion 本身支持该字段，只需 <c>IssuerSigningKey</c> 填公钥 PEM、<c>IssuerSigningPrivateKey</c> 填私钥 PEM；</description></item>
    /// <item><description>额外的 <c>JWTSettings:RsaPublicKeys</c>（字符串数组，PEM）用于<b>双密钥轮换</b>：
    /// 新旧公钥同时在册，按令牌 <c>kid</c> 选择，等旧令牌自然过期后再删旧公钥；</description></item>
    /// <item><description>暴露 <c>GET /.well-known/jwks.json</c>（匿名），下游服务可直接拉公钥做校验，不必再共享对称密钥。</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// 注意：这里所有读取都走传入的 <see cref="IConfiguration"/>，<b>不要用 <c>App.GetConfig</c></b>——
    /// 装配阶段 Furion 的静态 <c>App</c> 还没初始化，访问它会直接抛空引用。
    /// </para>
    /// </remarks>
    public static class JwtKeyProvider
    {
        /// <summary>
        /// JWKS 端点路径
        /// </summary>
        public const string JwksPath = "/.well-known/jwks.json";

        /// <summary>
        /// 当前签名算法（默认 HS256，保持历史行为）
        /// </summary>
        public static string GetAlgorithm(IConfiguration configuration)
            => configuration["JWTSettings:Algorithm"] ?? "HS256";

        /// <summary>
        /// 是否是非对称算法（RS*/PS*/ES*）
        /// </summary>
        public static bool IsAsymmetric(string algorithm)
            => algorithm.StartsWith("RS", StringComparison.OrdinalIgnoreCase)
               || algorithm.StartsWith("PS", StringComparison.OrdinalIgnoreCase)
               || algorithm.StartsWith("ES", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 配好 JWKS 之后，启动时给一条提示（HS256 共享密钥是最常见的误配）
        /// </summary>
        public static void WarnIfSymmetric(IConfiguration configuration)
        {
            var algorithm = GetAlgorithm(configuration);

            if (IsAsymmetric(algorithm))
            {
                if (GetPublicKeyMaterial(configuration, algorithm).Count == 0)
                {
                    Console.Error.WriteLine("[BaseCore] 提示：JWTSettings:Algorithm 已设为非对称算法，但没有解析到任何公钥 PEM，" +
                        "JWKS 端点将返回空 keys，下游无法自助校验。请检查 IssuerSigningKey / RsaPublicKeys。");
                }

                return;
            }

            Console.Error.WriteLine("[BaseCore] 提示：JWT 当前使用 " + algorithm + " 对称密钥（所有服务共享同一个字符串）。" +
                "跨服务部署建议改用 RS256：JWTSettings:Algorithm=RS256、IssuerSigningKey=公钥 PEM、IssuerSigningPrivateKey=私钥 PEM，" +
                "下游从 /.well-known/jwks.json 取公钥即可，不需要分发对称密钥。");
        }

        /// <summary>
        /// 把「按 kid 选公钥」的解析器挂到验证参数上（仅非对称模式）
        /// </summary>
        public static void Configure(JwtBearerOptions options, IConfiguration configuration)
        {
            var algorithm = GetAlgorithm(configuration);
            if (!IsAsymmetric(algorithm))
            {
                return;
            }

            var keys = GetSecurityKeys(configuration, algorithm);
            if (keys.Count == 0)
            {
                return;
            }

            var parameters = options.TokenValidationParameters ??= new TokenValidationParameters();

            // 非对称模式下一律以解析器给出的公钥为准：
            // 否则 Furion 传入的对称密钥会和公钥一起参与校验（HS256 伪造令牌仍可能通过）
            parameters.IssuerSigningKeyResolver = (token, securityToken, kid, validationParameters) =>
            {
                if (string.IsNullOrWhiteSpace(kid))
                {
                    return keys;
                }

                var matched = keys.Where(x => string.Equals(x.KeyId, kid, StringComparison.OrdinalIgnoreCase)).ToList();
                return matched.Count > 0 ? matched : keys;
            };
        }

        /// <summary>
        /// JWKS 文档（RFC 7517）
        /// </summary>
        public static string BuildJwksJson(IConfiguration configuration)
        {
            var algorithm = GetAlgorithm(configuration);
            var jwkList = new List<Dictionary<string, string>>();

            foreach (var (kid, pem) in GetPublicKeyMaterial(configuration, algorithm))
            {
                try
                {
                    if (IsEcKey(pem, algorithm))
                    {
                        using var ecdsa = ECDsa.Create();
                        ecdsa.ImportFromPem(pem);
                        var ec = ecdsa.ExportParameters(false);
                        jwkList.Add(new Dictionary<string, string>
                        {
                            ["kty"] = "EC",
                            ["use"] = "sig",
                            ["alg"] = algorithm,
                            ["kid"] = kid,
                            ["crv"] = ec.Curve.Oid.FriendlyName switch
                            {
                                "nistP256" or "ECDSA_P256" => "P-256",
                                "nistP384" or "ECDSA_P384" => "P-384",
                                "nistP521" or "ECDSA_P521" => "P-521",
                                _ => "P-256",
                            },
                            ["x"] = Base64UrlEncoder.Encode(ec.Q.X),
                            ["y"] = Base64UrlEncoder.Encode(ec.Q.Y),
                        });
                        continue;
                    }

                    using var rsa = RSA.Create();
                    rsa.ImportFromPem(pem);
                    var rsaParameters = rsa.ExportParameters(false);
                    jwkList.Add(new Dictionary<string, string>
                    {
                        ["kty"] = "RSA",
                        ["use"] = "sig",
                        ["alg"] = algorithm,
                        ["kid"] = kid,
                        ["n"] = Base64UrlEncoder.Encode(rsaParameters.Modulus),
                        ["e"] = Base64UrlEncoder.Encode(rsaParameters.Exponent),
                    });
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[BaseCore] 解析公钥失败（kid={kid}）：{ex.Message}");
                }
            }

            return System.Text.Json.JsonSerializer.Serialize(new { keys = jwkList });
        }

        private static bool IsEcKey(string pem, string algorithm)
            => pem.Contains("BEGIN EC PUBLIC KEY", StringComparison.OrdinalIgnoreCase)
               || (algorithm.StartsWith("ES", StringComparison.OrdinalIgnoreCase)
                   && !pem.Contains("BEGIN RSA PUBLIC KEY", StringComparison.OrdinalIgnoreCase));

        private static List<(string Kid, string Pem)> GetPublicKeyMaterial(IConfiguration configuration, string algorithm)
        {
            var configuredKid = configuration["JWTSettings:Kid"];
            var result = new List<(string Kid, string Pem)>();

            var primary = configuration["JWTSettings:IssuerSigningKey"];
            if (!string.IsNullOrWhiteSpace(primary) && primary.Contains("BEGIN", StringComparison.OrdinalIgnoreCase))
            {
                result.Add((BuildKid(primary, configuredKid), primary));
            }
            else if (!string.IsNullOrWhiteSpace(primary) && IsAsymmetric(algorithm))
            {
                // 配了非对称算法却把对称字符串留在 IssuerSigningKey：给出明确提示，避免 JWKS 空着
                Console.Error.WriteLine("[BaseCore] 提示：JWTSettings:IssuerSigningKey 不是 PEM 公钥，JWKS 不会包含它。");
            }

            foreach (var extra in configuration.GetSection("JWTSettings:RsaPublicKeys").Get<string[]>() ?? [])
            {
                if (string.IsNullOrWhiteSpace(extra) || !extra.Contains("BEGIN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 轮换过渡期的旧公钥：**必须按内容派生 kid**，不能套用当前 Kid——
                // 否则多把公钥同 kid，下面的 GroupBy 会只剩第一把，旧公钥被悄悄丢掉，
                // 轮换窗口内旧令牌全部验签失败（且 JWKS 里也看不到旧公钥）。
                result.Add((BuildKid(extra, configuredKid: null), extra));
            }

            return result
                .GroupBy(x => x.Kid, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
        }

        private static List<SecurityKey> GetSecurityKeys(IConfiguration configuration, string algorithm)
        {
            var keys = new List<SecurityKey>();

            foreach (var (kid, pem) in GetPublicKeyMaterial(configuration, algorithm))
            {
                try
                {
                    if (IsEcKey(pem, algorithm))
                    {
                        var ecdsa = ECDsa.Create();
                        ecdsa.ImportFromPem(pem);
                        keys.Add(new ECDsaSecurityKey(ecdsa) { KeyId = kid });
                    }
                    else
                    {
                        var rsa = RSA.Create();
                        rsa.ImportFromPem(pem);
                        keys.Add(new RsaSecurityKey(rsa) { KeyId = kid });
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[BaseCore] 解析公钥失败（kid={kid}）：{ex.Message}");
                }
            }

            return keys;
        }

        /// <summary>
        /// kid：优先配置值；否则取公钥内容的 SHA256 前 16 位十六进制（同一把钥匙恒定）
        /// </summary>
        private static string BuildKid(string pem, string? configuredKid)
        {
            if (!string.IsNullOrWhiteSpace(configuredKid))
            {
                return configuredKid;
            }

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(pem.Trim()));
            return "k-" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
        }
    }
}
