using Microsoft.AspNetCore.Mvc.Filters;
using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// <see cref="DlsTranLockAttribute"/> 的 MVC 执行入口（API 接口层）。
    /// <para>
    /// 调用顺序与拆分前完全一致：<b>先拿 Redis 锁 → 再开 SqlSugar 事务 → 执行 Action →
    /// 提交事务 → finally 释放锁</b>；Action 抛异常时回滚事务并原样抛出。
    /// </para>
    /// <para>
    /// 由特性通过 <see cref="IFilterFactory"/> 为每个请求新建实例，
    /// 因此内部任何字段都只属于这一次请求；锁 Key/锁值、Db 连接一律走局部变量。
    /// </para>
    /// </summary>
    internal sealed class DlsTranLockFilter : IAsyncActionFilter
    {
        private readonly DlsTranLockAttribute _attribute;

        public DlsTranLockFilter(DlsTranLockAttribute attribute)
        {
            _attribute = attribute;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            // 每次请求各自持有自己的锁信息（局部变量，绝不放字段）
            var lease = await DlsTranLockLease.AcquireAsync(
                _attribute,
                DlsTranLockKeyBuilder.FromActionContext(_attribute.Key, context));

            ISqlSugarClient? db = null;
            try
            {
                // 先Redis锁（已获取）→ 开启事务
                db = await DlsTranTransactionScope.BeginAsync(_attribute);

                // 执行目标 Action
                var executedContext = await next();

                if (executedContext.Exception != null && !executedContext.ExceptionHandled)
                {
                    throw executedContext.Exception;
                }

                await DlsTranTransactionScope.CommitAsync(_attribute, db);
            }
            catch (Exception)
            {
                await DlsTranTransactionScope.RollbackAsync(_attribute, db);

                throw;
            }
            finally
            {
                await lease.ReleaseAsync();
            }
        }
    }
}
