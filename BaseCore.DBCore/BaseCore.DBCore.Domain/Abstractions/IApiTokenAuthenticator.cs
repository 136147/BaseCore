using BaseCore.DBCore.ViewModel;

namespace BaseCore.DBCore.Domain;

/// <summary>
/// 接口令牌（<c>X-Api-Token: bcak_xxx</c>）的校验入口，供鉴权链 <c>JwtHandler</c> 使用。
/// </summary>
/// <remarks>
/// <para>
/// 2026-11 解耦：<c>JwtHandler</c>（横切层 BaseCore.Core）原来直接引 Biz.Domain 的
/// <c>SysApiTokenService</c> 与其静态判定方法（<c>IsIpAllowed</c>/<c>IsPathAllowed</c>/<c>HasJobScope</c>），
/// 形成 <c>Core → Biz</c> 的反向依赖。现在 Core 只依赖本接口，实现（<c>ApiTokenAuthenticator</c>）
/// 留在 Biz.Domain，依赖方向变成 <c>Biz → DBCore.Domain（接口）</c>。
/// </para>
/// <para>
/// 令牌的存储、前缀解析、范围语法都在实现侧；这里的签名与实现一一对应，不做二次加工。
/// 令牌前缀常量见 <c>BaseCore.ApiTokenContract.Scheme</c>（BaseCore.Dependencies，Core 与 Biz 共用一份）。
/// </para>
/// </remarks>
public interface IApiTokenAuthenticator
{
    /// <summary>
    /// 校验令牌明文（含前缀）。返回 null = 无效、已过期、已停用或被软删。
    /// </summary>
    /// <param name="rawToken">完整令牌明文，例如 <c>bcak_xxx</c></param>
    Task<SysApiTokenAuthInfo?> ValidateAsync(string rawToken);

    /// <summary>
    /// 判断来源 IP 是否落在令牌的白名单内（白名单为空表示不限制）。
    /// </summary>
    bool IsIpAllowed(string? allowIps, string? ip);

    /// <summary>
    /// 判断「控制器:动作」或路径前缀是否在令牌的授权范围内（留空即一律拒绝）。
    /// </summary>
    bool IsPathAllowed(string? scopes, string controller, string action, string path);

    /// <summary>
    /// 令牌是否带定时任务范围（<c>job:*</c>）：调度服务调接口时跳过平台接口的双向隔离。
    /// </summary>
    bool HasJobScope(string? scopes);

    /// <summary>
    /// 记录一次使用（次数 + 最后使用时间）。失败不影响业务调用。
    /// </summary>
    Task RecordUsageAsync(decimal tokenId);
}
