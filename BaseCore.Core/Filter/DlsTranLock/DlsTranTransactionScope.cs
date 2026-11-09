using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// SqlSugar 事务的开启 / 提交 / 回滚。
    /// <para>
    /// 事务开关来自 <see cref="DlsTranLockAttribute.Tran"/>（主库）与
    /// <see cref="DlsTranLockAttribute.TranAll"/>（多租户/多库事务）；
    /// 事务标记写到"当前请求作用域"的 <see cref="UserContextService"/> 上。
    /// </para>
    /// </summary>
    internal static class DlsTranTransactionScope
    {
        /// <summary>
        /// 取当前请求作用域的 SqlSugar 客户端（避免从根容器拿共享实例）
        /// </summary>
        internal static ISqlSugarClient GetDb()
        {
            var scopedProvider = App.HttpContext?.RequestServices;
            if (scopedProvider?.GetService(typeof(ISqlSugarClient)) is ISqlSugarClient scopedDb)
            {
                return scopedDb;
            }

            return ServiceResolver.Get<ISqlSugarClient>()
                ?? throw new InvalidOperationException("SqlSugar 未注册，无法开启事务：请调用 AddBaseCoreData()。");
        }

        /// <summary>
        /// 开启事务（异步），返回本次调用独占的连接；未开启事务时返回 null
        /// </summary>
        internal static async Task<ISqlSugarClient?> BeginAsync(DlsTranLockAttribute attribute)
        {
            if (!attribute.Tran && !attribute.TranAll)
            {
                return null;
            }

            var db = GetDb();

            if (attribute.TranAll)
            {
                // 多租户
                await db.AsTenant().BeginTranAsync();
            }
            else
            {
                // 主库
                await db.Ado.BeginTranAsync();
            }

            SetTranFlag(true);

            return db;
        }

        /// <summary>
        /// 开启事务（同步），返回本次调用独占的连接；未开启事务时返回 null
        /// </summary>
        internal static ISqlSugarClient? Begin(DlsTranLockAttribute attribute)
        {
            if (!attribute.Tran && !attribute.TranAll)
            {
                return null;
            }

            var db = GetDb();

            if (attribute.TranAll)
            {
                db.AsTenant().BeginTran();
            }
            else
            {
                db.Ado.BeginTran();
            }

            SetTranFlag(true);

            return db;
        }

        /// <summary>
        /// 提交事务（异步）
        /// </summary>
        internal static async Task CommitAsync(DlsTranLockAttribute attribute, ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (attribute.TranAll)
            {
                await db.AsTenant().CommitTranAsync();
            }
            else
            {
                await db.Ado.CommitTranAsync();
            }

            SetTranFlag(false);
        }

        /// <summary>
        /// 提交事务（同步）
        /// </summary>
        internal static void Commit(DlsTranLockAttribute attribute, ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (attribute.TranAll)
            {
                db.AsTenant().CommitTran();
            }
            else
            {
                db.Ado.CommitTran();
            }

            SetTranFlag(false);
        }

        /// <summary>
        /// 撤回事务（同步）
        /// </summary>
        internal static void Rollback(DlsTranLockAttribute attribute, ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (attribute.TranAll)
            {
                db.AsTenant().RollbackTran();
            }
            else
            {
                db.Ado.RollbackTran();
            }

            SetTranFlag(false);
        }

        /// <summary>
        /// 撤回事务（异步）
        /// </summary>
        internal static async Task RollbackAsync(DlsTranLockAttribute attribute, ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (attribute.TranAll)
            {
                await db.AsTenant().RollbackTranAsync();
            }
            else
            {
                await db.Ado.RollbackTranAsync();
            }

            SetTranFlag(false);
        }

        /// <summary>
        /// 事务标记写到"当前请求作用域"的 UserContextService 上。
        /// 不能用字段缓存（Attribute 单例复用，缓存到的是根容器里的那段实例）。
        /// </summary>
        private static void SetTranFlag(bool isTran)
        {
            var scopedProvider = App.HttpContext?.RequestServices;
            if (scopedProvider?.GetService(typeof(UserContextService)) is UserContextService userContext)
            {
                userContext.SetTran(isTran);
            }
        }
    }
}
