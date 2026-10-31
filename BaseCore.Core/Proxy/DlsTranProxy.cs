using Furion.Reflection;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Furion.DependencyInjection;

namespace BaseCore.Core
{
    /// <summary>
    /// 分布式锁+事务代理类
    /// </summary>
    public class DlsTranProxy : AspectDispatchProxy, IDispatchProxy
    {
        public object Target { get; set; }
        public IServiceProvider Services { get; set; }

        public override object Invoke(MethodInfo method, object[] args)
        {
            var dls = GetDlsAttr(method);

            // 有特性时由 OnExec 内部完成「加锁 → 开事务 → 调用原方法 → 提交」，
            // 此处不能再调用一次原方法（否则方法会执行两遍，且加锁/事务那次的结果被丢弃）
            if (dls != null)
            {
                return dls.OnExec(method, args, Target);
            }

            return method.Invoke(Target, args)!;
        }

        public override async Task InvokeAsync(MethodInfo method, object[] args)
        {
            var dls = GetDlsAttr(method);

            if (dls != null)
            {
                await dls.OnExecAsync(method, args, Target);
            }
            else
            {
                await InvokeOriginalAsync(method, args);
            }
            return;
        }

        public override async Task<T> InvokeAsyncT<T>(MethodInfo method, object[] args)
        {
            var dls = GetDlsAttr(method);

            if (dls != null)
            {
                return await dls.OnExecAsync<T>(method, args, Target);
            }
            else
            {
                return await InvokeOriginalAsync<T>(method, args);
            }
        }

        /// <summary>
        /// 辅助方法：调用原始方法并等待完成（不返回值）
        /// </summary>
        /// <param name="method"></param>
        /// <param name="args"></param>
        /// <returns></returns>
        private async Task InvokeOriginalAsync(MethodInfo method, object[] args)
        {
            var result = method.Invoke(Target, args);
            if (result is Task task)
            {
                await task.ConfigureAwait(false);
            }
            // 如果原始方法是同步的，result 不是 Task，则无需等待
        }

        /// <summary>
        /// 辅助方法：调用原始方法并转换返回值
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="method"></param>
        /// <param name="args"></param>
        /// <returns></returns>
        private async Task<T> InvokeOriginalAsync<T>(MethodInfo method, object[] args)
        {
            var result = method.Invoke(Target, args);
            if (result is Task task)
            {
                await task.ConfigureAwait(false);
                if (result is Task<T> taskT)
                    return await taskT.ConfigureAwait(false);
                return default;
            }
            return (T)result;
        }

        /// <summary>
        /// 取方法上的 DlsTranLock 特性；不要缓存到字段（代理实例可能被复用，字段会成为跨请求共享状态）
        /// </summary>
        private static DlsTranLockAttribute? GetDlsAttr(MethodInfo method)
        {
            return method.IsDefined(typeof(DlsTranLockAttribute), true)
                ? method.GetCustomAttribute<DlsTranLockAttribute>(inherit: true)
                : null;
        }
    }
}
