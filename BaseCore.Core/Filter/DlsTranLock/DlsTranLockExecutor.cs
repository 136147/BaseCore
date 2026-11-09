using SqlSugar;
using System.Reflection;

namespace BaseCore
{
    /// <summary>
    /// <see cref="DlsTranLockAttribute"/> 的手写 AOP 执行入口（服务层，供
    /// <c>BaseCore.Core/Proxy/DlsTranProxy.cs</c> 调用）。
    /// <para>
    /// 与过滤器路径保持同一套语义：<b>加锁 → 开事务 → 调原方法 → 提交 → finally 释放锁</b>，
    /// 异常时回滚并原样抛出。区别只是"目标方法"由反射调用而不是 MVC 管线调用。
    /// </para>
    /// </summary>
    internal static class DlsTranLockExecutor
    {
        /// <summary>
        /// Proxy（异步，无返回值）
        /// </summary>
        internal static async Task OnExecAsync(DlsTranLockAttribute attribute, MethodInfo method, object[] args, object target)
        {
            var lease = await DlsTranLockLease.AcquireAsync(attribute, DlsTranLockKeyBuilder.FromMethodArgs(attribute.Key, args));

            ISqlSugarClient? db = null;
            try
            {
                db = await DlsTranTransactionScope.BeginAsync(attribute);

                await InvokeOriginalAsync(method, args, target);

                await DlsTranTransactionScope.CommitAsync(attribute, db);
            }
            catch (Exception)
            {
                await DlsTranTransactionScope.RollbackAsync(attribute, db);

                throw;
            }
            finally
            {
                await lease.ReleaseAsync();
            }
        }

        /// <summary>
        /// Proxy（异步，有返回值）
        /// </summary>
        internal static async Task<T> OnExecAsync<T>(DlsTranLockAttribute attribute, MethodInfo method, object[] args, object target)
        {
            var lease = await DlsTranLockLease.AcquireAsync(attribute, DlsTranLockKeyBuilder.FromMethodArgs(attribute.Key, args));

            ISqlSugarClient? db = null;
            try
            {
                db = await DlsTranTransactionScope.BeginAsync(attribute);

                var result = await InvokeOriginalAsync<T>(method, args, target);

                await DlsTranTransactionScope.CommitAsync(attribute, db);

                return result;
            }
            catch (Exception)
            {
                await DlsTranTransactionScope.RollbackAsync(attribute, db);

                throw;
            }
            finally
            {
                await lease.ReleaseAsync();
            }
        }

        /// <summary>
        /// 辅助方法：调用原始方法并等待完成（不返回值）
        /// </summary>
        private static async Task InvokeOriginalAsync(MethodInfo method, object[] args, object target)
        {
            var result = method.Invoke(target, args);
            if (result is Task task)
            {
                await task.ConfigureAwait(false);
            }
            // 如果原始方法是同步的，result 不是 Task，则无需等待
        }

        /// <summary>
        /// 辅助方法：调用原始方法并转换返回值
        /// </summary>
        private static async Task<T> InvokeOriginalAsync<T>(MethodInfo method, object[] args, object target)
        {
            var result = method.Invoke(target, args);
            if (result is Task task)
            {
                await task.ConfigureAwait(false);
                if (result is Task<T> taskT)
                {
                    return await taskT.ConfigureAwait(false);
                }

                return default!;
            }

            return (T)result!;
        }
    }
}
