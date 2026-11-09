using Furion;
using Microsoft.Extensions.DependencyInjection;

namespace BaseCore
{
    /// <summary>
    /// 服务定位的<b>唯一入口</b>。
    /// <para>
    /// 历史上 <c>App.GetService&lt;T&gt;()</c> 散落在过滤器、Redis 服务、业务基类、连接初始化等处（自有代码 11 处），
    /// 既无法统一加日志/兜底，也让单元测试无法替换依赖。收敛到这里之后：
    /// </para>
    /// <list type="bullet">
    /// <item>新代码请优先走<b>构造注入</b>（控制器、服务、过滤器都能注入）；</item>
    /// <item>只有「框架实例化、拿不到容器」的位置（特性/静态工具/开放泛型基类的无参构造）才允许调用本类；</item>
    /// <item>未来若要把 Furion 的静态容器换成 <c>IServiceProvider</c>，只需改这一个文件。</item>
    /// </list>
    /// </summary>
    public static class ServiceResolver
    {
        /// <summary>
        /// 从根容器/当前作用域取服务；容器未初始化（如控制台自检、设计时）时返回 <c>null</c>，不抛异常。
        /// </summary>
        public static T? Get<T>() where T : class
        {
            try
            {
                return App.GetService<T>();
            }
            catch
            {
                // Furion 的静态 App 在宿主启动前/装配早期尚未初始化，此时任何定位都会抛 NRE。
                // 定位失败让调用方走兜底分支，比直接崩掉进程更合适（自检工具会扫描这些代码路径）。
                return null;
            }
        }

        /// <summary>
        /// 按类型取服务（用于可空的可选依赖，如 <c>IAuditNameResolver</c>）。
        /// </summary>
        public static object? Get(Type serviceType)
        {
            try
            {
                return App.GetService(serviceType);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 只从<b>当前请求作用域</b>取（拿不到就返回 null，不会回落到根容器）。
        /// 适用于「拿到根容器的单例就是错的」场景，如 SqlSugar 的 Scoped 客户端。
        /// </summary>
        public static T? GetFromRequestScope<T>() where T : class
        {
            try
            {
                return App.HttpContext?.RequestServices?.GetService(typeof(T)) as T;
            }
            catch
            {
                return null;
            }
        }
    }
}
