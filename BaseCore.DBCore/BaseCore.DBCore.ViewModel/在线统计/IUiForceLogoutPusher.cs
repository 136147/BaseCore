using System.Threading.Tasks;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 强制下线的实时推送出口（由 Web 宿主实现并注册，业务层只依赖这个接口）。
    /// </summary>
    /// <remarks>
    /// 为什么要这个接口：在线用户「强制下线」发生在业务工程（BaseCore.Base.Application 的控制器）里，
    /// 而 SignalR 推送器在界面工程（BaseCore.Admin）。业务工程不能反向引用界面工程，
    /// 所以在这里放一个最小接口，宿主启动时把推送器注册进来，控制器按需取用。
    ///
    /// 没有实现（比如以后换了宿主）时取到的就是 null，调用方必须容忍：只删登录缓存，
    /// 被踢的页面要等下一次接口调用 401 才会退出（也就是修复前的表现）。
    /// </remarks>
    public interface IUiForceLogoutPusher
    {
        /// <summary>
        /// 把某个用户在该租户下的所有界面连接踢下线（前端收到 forceLogout 会弹窗并回登录页）。
        /// </summary>
        /// <returns>实际推送到的连接数；没有连接（用户已关页面）返回 0。</returns>
        Task<int> KickUserAsync(string tenantId, decimal userId, string reason);

        /// <summary>
        /// 踢掉同账号的<b>其它</b>界面会话，保留指定的那一份（单点登录：新登录的会话不被自己踢掉）。
        /// </summary>
        /// <param name="tenantId">租户编码</param>
        /// <param name="userId">用户主键</param>
        /// <param name="keepSessionId">要保留的界面会话 ID；为空表示不保留（全部踢）</param>
        /// <param name="reason">前端遮罩上显示的文案</param>
        /// <returns>实际推送到的连接数。</returns>
        Task<int> KickOtherSessionsAsync(string tenantId, decimal userId, string? keepSessionId, string reason);

        /// <summary>
        /// 只踢某一个界面会话的连接（同一台设备换账号登录、或者按会话强制下线时用）。
        /// </summary>
        /// <returns>实际推送到的连接数。</returns>
        Task<int> KickSessionAsync(string sessionId, string reason);
    }
}
