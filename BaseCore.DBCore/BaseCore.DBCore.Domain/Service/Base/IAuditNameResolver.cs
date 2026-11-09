using SqlSugar;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 审计人昵称解析器（可选扩展点）
    /// </summary>
    /// <remarks>
    /// <c>BaseServiceT</c> 默认按主键查本地 <c>SYS_USER</c>；用户中心拆成独立服务、
    /// 或审计人来自外部目录时，实现本接口并注册到 DI 即可全局替换（优先于派生服务的覆写）。
    /// <para>
    /// 约束：只返回「主键 → 显示名」，不要在这里做权限过滤或返回别的字段；
    /// 抛异常不会影响接口主流程（调用方会降级成空名字并记一条 <c>[降级]</c> 日志）。
    /// </para>
    /// </remarks>
    public interface IAuditNameResolver
    {
        /// <summary>
        /// 批量解析昵称
        /// </summary>
        /// <param name="db">调用方当前使用的连接（分页查询走的就是它，别换成默认连接）</param>
        /// <param name="userIds">用户主键集合（已去重、且都大于 0）</param>
        /// <returns>主键 → 显示名（昵称 → 用户名 → 账号 的降级顺序由实现决定）</returns>
        Task<Dictionary<decimal, string>> ResolveAsync(ISqlSugarClient db, List<decimal> userIds);
    }
}
