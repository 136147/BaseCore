using System.Threading;
using System.Threading.Tasks;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 登录会话权限码刷新器（可选扩展点）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 接口级授权（<c>JwtHandler</c>）只比对登录缓存里的权限码快照，鉴权链路明确「只读缓存、不查库」，
    /// 所以角色授权保存后必须把这批用户「已登录会话」里的 <c>PermissionCodes</c> 就地刷成最新；
    /// 否则被授权的用户要等重新登录才生效——用户看到的就是「按钮已经授权了，接口还是 403」。
    /// 权限回收同样依赖这一步，不然收回的权限在旧会话里还能继续用。
    /// </para>
    /// <para>
    /// 实现放在 <c>BaseCore.Core</c>（只有它拿得到 <c>LoginCacheService</c> 与登录库的 Redis 细节），
    /// 本接口放 DBCore 只是为了让 Biz.Domain 能引用；未注册实现时调用方跳过，
    /// 不影响授权保存本身（只是恢复成「重登生效」的老行为）。
    /// </para>
    /// </remarks>
    public interface ILoginPermissionCache
    {
        /// <summary>
        /// 刷新「租户角色」下所有用户的会话权限码
        /// </summary>
        /// <param name="roleId">角色主键（SYS_ROLE）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>被刷新的会话数量</returns>
        Task<int> RefreshByRoleAsync(decimal roleId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 刷新「平台角色」下所有用户的会话权限码
        /// </summary>
        /// <param name="platRoleId">平台角色主键（PLAT_ROLE）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>被刷新的会话数量</returns>
        Task<int> RefreshByPlatRoleAsync(decimal platRoleId, CancellationToken cancellationToken = default);
    }
}
