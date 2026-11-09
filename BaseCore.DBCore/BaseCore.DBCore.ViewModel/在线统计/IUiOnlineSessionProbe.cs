namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 界面会话存活探测：由管理界面工程（<c>BaseCore.Admin</c>）实现，业务层用它判断
    /// 「这条在线记录对应的界面会话是否还活着」。
    /// </summary>
    /// <remarks>
    /// 为什么接口放在 ViewModel 而不是 BaseCore.Admin：
    /// <c>BaseCore.Base.Application</c> 只引 <c>BaseCore.Base.Domain</c>，看不到界面工程；
    /// 而界面会话真正存在哪（Redis 的 <c>UiSession:</c> / <c>UiDevice:</c> 键）只有界面工程知道。
    /// 两边共同可见的沉淀层就是本工程，所以和 <see cref="IUiForceLogoutPusher"/> 同一套路：
    /// 接口在 ViewModel、实现在 Admin、由宿主的 DI 接起来。
    /// <para>
    /// 取不到实现时（例如只用框架 API、没接管理界面），业务层退回老行为：
    /// 不判断会话存活，按 <c>SYS_ONLINE.ONLINESTATUS</c> 原样展示。
    /// </para>
    /// </remarks>
    public interface IUiOnlineSessionProbe
    {
        /// <summary>
        /// 某台界面设备（设备 Cookie / 设备指纹）当前是否还有活着的界面会话。
        /// </summary>
        /// <param name="deviceId">设备标识（SYS_ONLINE.DEVICEID）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>
        /// true=设备仍绑着一个未过期的界面会话；false=设备没有绑定、或绑定的会话已经过期/被踢。
        /// 设备标识为空时返回 null，表示「无法判定」，调用方应保留该行。
        /// </returns>
        Task<bool?> IsDeviceActiveAsync(string? deviceId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 某台界面设备当前绑定的会话何时过期（「在线用户」的「过期时间」列用它）。
        /// </summary>
        /// <param name="deviceId">设备标识（SYS_ONLINE.DEVICEID）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>
        /// 会话滑动过期的绝对时间；设备没有绑定界面会话/取不到实现时返回 null，调用方自行退回其它口径。
        /// 读这个值**不能续期**：列表会被反复刷新，一续期就永远显示「还有 2 小时」，看不出快要掉线。
        /// </returns>
        Task<DateTime?> GetSessionExpireAtAsync(string? deviceId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 某一个界面会话（在线行自己的 <c>SYS_ONLINE.UISESSIONID</c>）是否还活着。
        /// </summary>
        /// <param name="sessionId">界面会话 id（<c>UiSession:{sid}</c> 的 sid）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>
        /// true=会话键还在；false=已过期 / 被踢 / 参数为空。
        /// 与按设备判定不同，这里不需要「无法判定」的第三态：sid 就是这一行自己的会话 id。
        /// 判定**不续期**。
        /// </returns>
        Task<bool> IsSessionActiveAsync(string? sessionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 某一个界面会话何时过期（按行判定用，优先于按设备判定）。
        /// </summary>
        Task<DateTime?> GetSessionExpireAtBySessionIdAsync(string? sessionId, CancellationToken cancellationToken = default);
    }
}
