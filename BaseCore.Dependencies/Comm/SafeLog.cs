using LogHelper;

namespace BaseCore
{
    /// <summary>
    /// 「吞异常只记日志」的统一写法（S3-1 清理项）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 适用于<b>失败可接受</b>的旁路逻辑：在线活跃时间、审计昵称回填、日志落盘、缓存预热等。
    /// 内部 try/catch，异常一律记成 <c>[降级]</c> 开头的错误日志（便于告警规则把「降级」和真正的故障分开），
    /// <b>不向调用方抛出</b>，失败时返回 <see langword="false"/> / <paramref name="fallback"/>。
    /// </para>
    /// <para>
    /// <b>不要</b>用它包裹业务主流程：校验失败、数据不存在、越权这些必须让异常继续向上抛，
    /// 才能被统一结果提供器转成 <c>bizCode</c> 响应；包起来就变成「静默成功」，最难排查。
    /// </para>
    /// <para>
    /// 关键路径请保留显式 try/catch 以写清「为什么可以忽略」，但日志文案同样以 <c>[降级]</c> 开头。
    /// </para>
    /// </remarks>
    public static class SafeLog
    {
        /// <summary>错误日志文案统一前缀，告警规则按它筛「降级」。不要改写这个常量。</summary>
        public const string DegradePrefix = "[降级] ";

        /// <summary>
        /// 执行一段可失败的动作；异常记 <c>[降级]</c> 日志后返回 <see langword="false"/>。
        /// </summary>
        /// <param name="scenario">场景名（写进日志，例如「刷新在线用户最后活跃时间」）。</param>
        /// <param name="action">要执行的动作。</param>
        public static bool Execute(string scenario, Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, DegradePrefix + scenario);
                return false;
            }
        }

        /// <summary>
        /// <see cref="Execute(string, Action)"/> 的异步版本。
        /// </summary>
        public static async Task<bool> ExecuteAsync(string scenario, Func<Task> action)
        {
            try
            {
                await action().ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, DegradePrefix + scenario);
                return false;
            }
        }

        /// <summary>
        /// 执行一段可取值的动作；异常记 <c>[降级]</c> 日志后返回 <paramref name="fallback"/>。
        /// </summary>
        public static T? Try<T>(string scenario, Func<T> func, T? fallback = default)
        {
            try
            {
                return func();
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, DegradePrefix + scenario);
                return fallback;
            }
        }

        /// <summary>
        /// <see cref="Try{T}(string, Func{T}, T?)"/> 的异步版本。
        /// </summary>
        public static async Task<T?> TryAsync<T>(string scenario, Func<Task<T>> func, T? fallback = default)
        {
            try
            {
                return await func().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, DegradePrefix + scenario);
                return fallback;
            }
        }
    }
}
