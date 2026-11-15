using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.DBCore.Domain;

/// <summary>
/// 在线会话表（<c>SYS_ONLINE</c>）的写入入口。
/// </summary>
/// <remarks>
/// <para>
/// 2026-11 解耦：<c>LoginCacheService</c>（登录缓存，位于 BaseCore.Core）原来直接注入 Biz 模块的
/// <c>SysOnlineService</c> 来维护在线行，这让横切层 <c>BaseCore.Core</c> 反向依赖了业务模块
/// <c>BaseCore.Biz.Domain</c>。现在 Core 只依赖本接口，实现放在 Biz.Domain
/// （<c>OnlineSessionGateway</c>，内部转调 <c>SysOnlineService</c>），依赖方向变成
/// <c>Biz.Domain → DBCore.Domain（接口）</c>。接口放 DBCore 而不是 Core，是因为 Core 与 Biz
/// 都已经引用 DBCore.Domain：放这里两侧都能看到，不必新增 Biz → Core 的项目引用。
/// </para>
/// <para>
/// 只收口「登录缓存真正用到的那部分能力」：拿到库时间、刷新最后活跃、置离线、改令牌，
/// 以及给界面用的两个只读查询。业务侧要的其它在线管理能力（批量下线、按 IP 清理等）
/// 仍然直接用 <c>ISysOnlineService</c>，不要往这里加。
/// </para>
/// </remarks>
public interface IOnlineSessionGateway
{
    /// <summary>
    /// 取数据库服务器时间（会话里的「刷新时间」按库时间记，避免多实例时钟漂移）。
    /// </summary>
    DateTime GetDatabaseTime();

    /// <summary>
    /// 刷新在线行的「最后活跃时间」。
    /// </summary>
    /// <param name="id">在线行主键</param>
    Task<bool> UpdLastActiveAsync(decimal id);

    /// <summary>
    /// 把在线行置为离线。
    /// </summary>
    /// <param name="id">在线行主键</param>
    Task<bool> OfflineAsync(decimal id);

    /// <summary>
    /// 按「租户 + 用户 + 设备 + 界面会话」定位并置离线（缓存已被后登录会话覆盖时靠它兜底）。
    /// </summary>
    Task<bool> OfflineBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId);

    /// <summary>
    /// 更新在线行上的访问令牌与刷新令牌（按主键）。
    /// </summary>
    Task<bool> UpdTokenAsync(decimal id, string token, string refreshToken);

    /// <summary>
    /// 更新在线行上的访问令牌与刷新令牌（按界面会话标识）。
    /// </summary>
    Task<bool> UpdTokenBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId, string token, string refreshToken);

    /// <summary>
    /// 按主键取在线行（界面上「当前设备在线信息」用）。
    /// </summary>
    Task<SysOnlineOutDto> GetByIdAsync(decimal id);

    /// <summary>
    /// 按主键判断在线行是否仍然存在。
    /// </summary>
    Task<bool> CheckIdExistAsync(decimal id);
}
