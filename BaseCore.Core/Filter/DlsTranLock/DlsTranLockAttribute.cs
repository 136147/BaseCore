using Microsoft.AspNetCore.Mvc.Filters;
using System.Reflection;

namespace BaseCore
{
    /// <summary>
    /// 分布式锁 + 事务拦截器（API 接口层 / AOP 代理层共用）。
    /// <para>
    /// 本类现在只承载<b>元数据</b>（Key 模板、有效期、重试/等待策略、是否开事务），
    /// 具体执行逻辑拆到了同目录下的四个类里：
    /// <list type="bullet">
    /// <item><description><see cref="DlsTranLockFilter"/> —— MVC 过滤器入口（API 接口层）</description></item>
    /// <item><description><see cref="DlsTranLockExecutor"/> —— 手写 AOP 代理入口（服务层）</description></item>
    /// <item><description><see cref="DlsTranLockLease"/> —— Redis 分布式锁的获取/释放</description></item>
    /// <item><description><see cref="DlsTranTransactionScope"/> —— SqlSugar 事务的开启/提交/回滚</description></item>
    /// <item><description><see cref="DlsTranLockKeyBuilder"/> —— 锁 Key 的占位符解析</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// 重要：Attribute 实例在整个应用生命周期内只创建一次并被所有请求共享，
    /// 因此本类内部不允许保存任何与单次调用相关的可变状态——
    /// 锁 Key/锁值放在局部变量里，Db 连接、用户上下文都按"当前请求作用域"实时取，
    /// 否则并发请求会互相覆盖锁 Key、把别人的锁释放掉、或拿到错误的连接提交事务。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public class DlsTranLockAttribute : Attribute, IFilterFactory
    {
        /// <summary>
        /// 锁的 Key（支持占位符，如 "NumberDls:{data.Code}:{TenantId}"）
        /// </summary>
        public string Key { get; set; }

        /// <summary>
        /// 锁超时时间。取值来自 appsettings 的 Redis:DlsDbTime，该配置的单位是"分钟"，
        /// 因此这里按分钟使用（历史属性名保留 Seconds，勿按秒理解）
        /// <para>
        /// 默认 <c>0</c> 表示"未显式指定"：真正取值在 <see cref="ResolveExpiry"/> 里做，
        /// 因为它必须发生在运行时。<b>不要</b>把默认值写成 <c>AppSettingsConfigHelper.DlsDbTime</c>——
        /// 属性初始化器会在特性实例构造时执行，而特性实例可能在任何时候被反射创建
        /// （单元测试、扫描统计、AOP 代理生成），那时配置系统还没初始化，
        /// <c>App.GetConfig</c> 会直接抛 NullReferenceException，把"读一个特性"变成一次崩溃。
        /// </para>
        /// </summary>
        public int TimeoutSeconds { get; set; } = 0;

        /// <summary>
        /// 等待获取锁的时间（毫秒），默认 1000 毫秒
        /// </summary>
        public int WaitMilliseconds { get; set; } = 1000;

        /// <summary>
        /// 是否启用Redis锁
        /// </summary>
        public bool Lock { get; set; } = true;

        /// <summary>
        /// 获取锁失败时的最大重试次数
        /// </summary>
        public int RetryCount { get; set; } = 3;

        /// <summary>
        /// 是否重试
        /// </summary>
        public bool Retry { get; set; } = false;

        /// <summary>
        /// 是否等待-适配长时间锁定的场景（如批量操作），开启后会持续尝试获取锁直到成功，慎用！建议配合合理的 TimeoutSeconds 和 ErrorMessage 提示用户
        /// </summary>
        public bool Wait { get; set; } = false;

        /// <summary>
        /// 获取锁失败时的提示信息
        /// </summary>
        public string ErrorMessage { get; set; } = "操作正在进行中，请稍后再试";

        /// <summary>
        /// 默认开启事务
        /// </summary>
        public bool Tran { get; set; } = true;

        /// <summary>
        /// 默认不开启多租户事务
        /// </summary>
        public bool TranAll { get; set; } = false;

        /// <summary>
        /// Wait 模式下的最大轮询次数
        /// </summary>
        internal const int MaxWaitTimes = 50;

        public DlsTranLockAttribute(string key)
        {
            Key = key;
        }

        /// <summary>
        /// 计算本次加锁的有效期（分钟）：显式设置优先，否则回落到配置 Redis:DlsDbTime
        /// </summary>
        internal TimeSpan ResolveExpiry()
        {
            var minutes = TimeoutSeconds > 0 ? TimeoutSeconds : AppSettingsConfigHelper.DlsDbTime;

            return TimeSpan.FromMinutes(minutes);
        }

        /// <summary>
        /// 由框架调用，产出真正执行"加锁 + 事务"的过滤器实例。
        /// <para>
        /// 特性本身是单例复用的，所以每次请求都新建一个过滤器实例：
        /// 过滤器不持有跨请求状态（锁与连接都在局部变量里），新建成本可以忽略。
        /// </para>
        /// </summary>
        public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
            => new DlsTranLockFilter(this);

        /// <summary>
        /// 过滤器实例与请求一一对应，不能复用
        /// </summary>
        public bool IsReusable => false;

        #region AOP 代理入口（保持原签名，DlsTranProxy 无需改动）

        /// <summary>
        /// Proxy（同步）：<b>不再支持</b>，命中即抛。
        /// <para>
        /// 同步加锁只能靠 <c>Thread.Sleep</c> 阻塞线程（S3-3 已删除该路径，见
        /// <c>docs/BaseCore-代码框架分析.md</c> §6.4）。锁是 Redis I/O，必须异步：
        /// 把目标方法改成 <c>async Task</c> / <c>async Task&lt;T&gt;</c>，代理会自动走
        /// <see cref="OnExecAsync(MethodInfo, object[], object)"/>。
        /// </para>
        /// </summary>
        public object OnExec(MethodInfo method, object[] args, object target)
            => throw new InvalidOperationException(
                $"[DlsTranLock] 同步方法不支持加锁：{target?.GetType().Name}.{method.Name}。请把该方法改为 async Task 后重试。");

        /// <summary>
        /// Proxy（异步，无返回值）
        /// </summary>
        public Task OnExecAsync(MethodInfo method, object[] args, object target)
            => DlsTranLockExecutor.OnExecAsync(this, method, args, target);

        /// <summary>
        /// Proxy（异步，有返回值）
        /// </summary>
        public Task<T> OnExecAsync<T>(MethodInfo method, object[] args, object target)
            => DlsTranLockExecutor.OnExecAsync<T>(this, method, args, target);

        #endregion
    }
}
