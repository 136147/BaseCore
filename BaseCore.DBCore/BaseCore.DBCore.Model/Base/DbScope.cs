using SqlSugar;

namespace BaseCore;

/// <summary>
/// 查询过滤器作用域：把「要绕过哪个过滤器」写进方法名，替换掉含义模糊的裸 <c>ClearFilter()</c>。
/// </summary>
/// <remarks>
/// <para>
/// 裸 <c>Queryable&lt;T&gt;().ForPlatform()</c> 会把该实体上注册的<b>所有</b>过滤器一起摘掉——
/// 既摘软删（<see cref="IDeleded"/>）也摘租户（<see cref="ITenantInfo"/>）。调用方通常只想绕过其中一个，
/// 于是不得不各自补一句 <c>!x.IsDeleted</c> 把被误放出来的软删行再筛回去；漏写就是脏数据。
/// </para>
/// <para>
/// 这里是**查询级**作用域（返回 <see cref="ISugarQueryable{T}"/>），不修改全局过滤器状态，
/// 因此不需要 <c>using</c>、也不会影响同请求里其它查询。
/// 真正需要改全局过滤器状态时走 <c>db.QueryFilter.ClearAndBackup&lt;T&gt;()</c> + <c>Restore()</c>（见垃圾站）。
/// </para>
/// <para>
/// 用法：
/// <code>
/// // 平台视角：跨租户查某条全局配置，但仍排除已软删
/// var row = await db.Queryable&lt;SysConfig&gt;().ForPlatform().Where(x =&gt; x.Code == code).FirstAsync();
///
/// // 垃圾站：必须看见已软删行
/// var deleted = await db.Queryable&lt;SysConfig&gt;().IncludingDeleted().Where(x =&gt; x.IsDeleted).ToListAsync();
/// </code>
/// </para>
/// </remarks>
public static class DbScope
{
    /// <summary>
    /// 包含已软删行（只摘软删过滤器）。
    /// </summary>
    /// <remarks>
    /// 用在这些场景：垃圾站列表/恢复、软删行的唯一索引冲突预检（软删行仍占唯一索引，重名会撞 23505）、
    /// 需要按主键定位一条「可能已被软删」的记录。
    /// </remarks>
    public static ISugarQueryable<T> IncludingDeleted<T>(this ISugarQueryable<T> query) where T : class, new()
        => query.ClearFilter<IDeleded>();

    /// <summary>
    /// 平台视角：跨租户（只摘租户过滤器），仍排除已软删。
    /// </summary>
    /// <remarks>
    /// 用在「显式带 TenantId 条件」或「全局行（TenantId 为空）」的读写：
    /// 平台管理页、登录前的品牌/字典读取、令牌校验、种子与租户初始化。
    /// 注意它只是**不再自动拼租户条件**，条件得自己写；写成 <c>.Where(x =&gt; x.TenantId == scope)</c> 才算闭环。
    /// </remarks>
    public static ISugarQueryable<T> ForPlatform<T>(this ISugarQueryable<T> query) where T : class, new()
        => query.ClearFilter<ITenantInfo>();

    /// <summary>
    /// 同时摘掉软删与租户（跨租户 + 含已软删）。
    /// </summary>
    public static ISugarQueryable<T> AllScopes<T>(this ISugarQueryable<T> query) where T : class, new()
        => query.ClearFilter<IDeleded, ITenantInfo>();

    /// <summary>
    /// 摘掉该实体上注册的**全部**过滤器（等价于旧的裸 <c>ClearFilter()</c>，语义「我什么都不要」）。
    /// </summary>
    /// <remarks>
    /// 只给「启动期/初始化」这类确实还没有租户上下文、也不需要软删语义的批处理用；
    /// 业务查询请改用 <see cref="ForPlatform{T}"/> 或 <see cref="IncludingDeleted{T}"/>。
    /// </remarks>
    public static ISugarQueryable<T> IgnoreAllFilters<T>(this ISugarQueryable<T> query) where T : class, new()
        => query.ClearFilter();
}
