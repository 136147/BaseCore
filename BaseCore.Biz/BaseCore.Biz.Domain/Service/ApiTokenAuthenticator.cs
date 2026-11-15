using BaseCore.DBCore.Domain;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Domain;

/// <summary>
/// <see cref="IApiTokenAuthenticator"/> 的默认实现：转调管理面的 <see cref="SysApiTokenService"/>。
/// </summary>
/// <remarks>
/// 鉴权链（<c>JwtHandler</c>，Core）只认接口；令牌的哈希比对、范围语法、IP 白名单判定都在
/// <see cref="SysApiTokenService"/> 里，这里只做一层薄适配，不复制逻辑，避免两套实现漂移。
/// </remarks>
/// <param name="tokens">接口令牌服务（Biz.Domain）</param>
public sealed class ApiTokenAuthenticator(SysApiTokenService tokens) : IApiTokenAuthenticator
{
    /// <inheritdoc />
    public Task<SysApiTokenAuthInfo?> ValidateAsync(string rawToken) => tokens.ValidateTokenAsync(rawToken);

    /// <inheritdoc />
    public bool IsIpAllowed(string? allowIps, string? ip) => SysApiTokenService.IsIpAllowed(allowIps, ip);

    /// <inheritdoc />
    public bool IsPathAllowed(string? scopes, string controller, string action, string path)
        => SysApiTokenService.IsPathAllowed(scopes, controller, action, path);

    /// <inheritdoc />
    public bool HasJobScope(string? scopes) => SysApiTokenService.HasJobScope(scopes);

    /// <inheritdoc />
    public Task RecordUsageAsync(decimal tokenId) => tokens.RecordUsageAsync(tokenId);
}
