using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Domain;

/// <summary>
/// <see cref="IOnlineSessionGateway"/> 的默认实现：转调管理面的 <see cref="SysOnlineService"/>。
/// </summary>
/// <remarks>
/// Core 只认接口（见 <see cref="IOnlineSessionGateway"/> 的说明），真正的在线行读写仍留在
/// <see cref="SysOnlineService"/>：界面「在线用户」页、按 IP 清理、批量下线等能力只有它有，
/// 所以这里只做一层薄适配，不复制 SQL。
/// </remarks>
/// <param name="online">在线会话服务（Biz.Domain）</param>
public sealed class OnlineSessionGateway(SysOnlineService online) : IOnlineSessionGateway
{
    /// <inheritdoc />
    public DateTime GetDatabaseTime() => online.Db.GetDate();

    /// <inheritdoc />
    public Task<bool> UpdLastActiveAsync(decimal id) => online.UpdLastActiveAsync(id);

    /// <inheritdoc />
    public Task<bool> OfflineAsync(decimal id) => online.Offline(id);

    /// <inheritdoc />
    public Task<bool> OfflineBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId)
        => online.OfflineBySessionAsync(tenantId, userId, deviceType, sessionId);

    /// <inheritdoc />
    public Task<bool> UpdTokenAsync(decimal id, string token, string refreshToken)
        => online.UpdTokenAsync(id, token, refreshToken);

    /// <inheritdoc />
    public Task<bool> UpdTokenBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId, string token, string refreshToken)
        => online.UpdTokenBySessionAsync(tenantId, userId, deviceType, sessionId, token, refreshToken);

    /// <inheritdoc />
    public Task<SysOnlineOutDto> GetByIdAsync(decimal id) => online.GetByIdAsync(id);

    /// <inheritdoc />
    public Task<bool> CheckIdExistAsync(decimal id) => online.CheckIdExistAsync(id);
}
