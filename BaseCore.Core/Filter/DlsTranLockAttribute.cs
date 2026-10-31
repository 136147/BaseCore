using BaseCore.Redis;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using SqlSugar;
using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Yitter.IdGenerator;

namespace BaseCore
{
    /// <summary>
    /// 分布式锁 + 事务拦截器（API 接口层 / AOP 代理层共用）
    /// <para>
    /// 重要：Attribute 实例在整个应用生命周期内只创建一次并被所有请求共享，
    /// 因此本类内部不允许保存任何与单次调用相关的可变状态——
    /// 锁 Key/锁值放在局部变量里，Db 连接、用户上下文都按"当前请求作用域"实时取，
    /// 否则并发请求会互相覆盖锁 Key、把别人的锁释放掉、或拿到错误的连接提交事务。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public class DlsTranLockAttribute : Attribute, IAsyncActionFilter
    {
        /// <summary>
        /// 锁的 Key（支持占位符，如 "NumberDls:{data.Code}:{TenantId}"）
        /// </summary>
        public string Key { get; set; }

        /// <summary>
        /// 锁超时时间。取值来自 appsettings 的 Redis:DlsDbTime，该配置的单位是"分钟"，
        /// 因此这里按分钟使用（历史属性名保留 Seconds，勿按秒理解）
        /// </summary>
        public int TimeoutSeconds { get; set; } = AppSettingsConfigHelper.DlsDbTime;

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
        private const int MaxWaitTimes = 50;

        private static readonly Regex _placeholderRegex = new Regex(@"\{([^}]+)\}", RegexOptions.Compiled);

        public DlsTranLockAttribute(string key)
        {
            Key = key;
        }

        /// <summary>
        /// IAsyncActionFilter
        /// </summary>
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            // 每次请求各自持有自己的锁信息（局部变量，绝不放字段）
            var lockToken = await AcquireLockAsync(BuildLockKeyFromTemplate(context));

            ISqlSugarClient? db = null;
            try
            {
                // 先Redis锁（已获取）→ 开启事务
                db = await BeginTranAsync();

                // 执行目标 Action
                var executedContext = await next();

                if (executedContext.Exception != null && !executedContext.ExceptionHandled)
                {
                    throw executedContext.Exception;
                }

                await CommitTranAsync(db);
            }
            catch (Exception)
            {
                await RollbackTranAsync(db);

                throw;
            }
            finally
            {
                await ReleaseLockAsync(lockToken);
            }
        }

        #region Proxy

        /// <summary>
        /// Proxy（同步）
        /// </summary>
        public object OnExec(MethodInfo method, object[] args, object target)
        {
            var lockToken = AcquireLock(BuildLockKeyFromTemplate(method, args));

            ISqlSugarClient? db = null;
            try
            {
                db = BeginTran();

                var result = method.Invoke(target, args);

                CommitTran(db);

                return result!;
            }
            catch (Exception)
            {
                RollbackTran(db);

                throw;
            }
            finally
            {
                ReleaseLock(lockToken);
            }
        }

        /// <summary>
        /// Proxy（异步，无返回值）
        /// </summary>
        public async Task OnExecAsync(MethodInfo method, object[] args, object target)
        {
            var lockToken = await AcquireLockAsync(BuildLockKeyFromTemplate(method, args));

            ISqlSugarClient? db = null;
            try
            {
                db = await BeginTranAsync();

                await InvokeOriginalAsync(method, args, target);

                await CommitTranAsync(db);
            }
            catch (Exception)
            {
                await RollbackTranAsync(db);

                throw;
            }
            finally
            {
                await ReleaseLockAsync(lockToken);
            }
        }

        /// <summary>
        /// Proxy（异步，有返回值）
        /// </summary>
        public async Task<T> OnExecAsync<T>(MethodInfo method, object[] args, object target)
        {
            var lockToken = await AcquireLockAsync(BuildLockKeyFromTemplate(method, args));

            ISqlSugarClient? db = null;
            try
            {
                db = await BeginTranAsync();

                var result = await InvokeOriginalAsync<T>(method, args, target);

                await CommitTranAsync(db);

                return result;
            }
            catch (Exception)
            {
                await RollbackTranAsync(db);

                throw;
            }
            finally
            {
                await ReleaseLockAsync(lockToken);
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
                    return await taskT.ConfigureAwait(false);
                return default!;
            }
            return (T)result!;
        }

        #endregion

        #region Redis相关

        /// <summary>
        /// 单次调用持有的锁（Key/Value 只能存在于局部变量中，不能放字段）
        /// </summary>
        private sealed class LockToken
        {
            public LockToken(DistributedLockService service, string key, long value)
            {
                Service = service;
                Key = key;
                Value = value;
            }

            public DistributedLockService Service { get; }

            public string Key { get; }

            public long Value { get; }
        }

        /// <summary>
        /// 建立锁（异步），返回本次请求独占的锁信息；未启用锁时返回 null
        /// </summary>
        private async Task<LockToken?> AcquireLockAsync(string lockKey)
        {
            if (!Lock)
            {
                return null;
            }

            var lockService = App.GetService<DistributedLockService>();
            var database = lockService.RedisDb;
            var lockValue = YitIdHelper.NextId();
            var expiry = TimeSpan.FromMinutes(TimeoutSeconds);

            var lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);

            if (!lockAcquired && Retry)
            {
                for (var i = 0; i < RetryCount && !lockAcquired; i++)
                {
                    await Task.Delay(WaitMilliseconds);
                    lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired && Wait)
            {
                for (var i = 0; i < MaxWaitTimes && !lockAcquired; i++)
                {
                    await Task.Delay(WaitMilliseconds);
                    lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired)
            {
                throw Oops.Err(StatusCodes.Status409Conflict, ErrorMessage);
            }

            return new LockToken(lockService, lockKey, lockValue);
        }

        /// <summary>
        /// 建立锁（同步），返回本次调用独占的锁信息；未启用锁时返回 null
        /// </summary>
        private LockToken? AcquireLock(string lockKey)
        {
            if (!Lock)
            {
                return null;
            }

            var lockService = App.GetService<DistributedLockService>();
            var database = lockService.RedisDb;
            var lockValue = YitIdHelper.NextId();
            var expiry = TimeSpan.FromMinutes(TimeoutSeconds);

            var lockAcquired = database.LockTake(lockKey, lockValue, expiry);

            if (!lockAcquired && Retry)
            {
                for (var i = 0; i < RetryCount && !lockAcquired; i++)
                {
                    Thread.Sleep(WaitMilliseconds);
                    lockAcquired = database.LockTake(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired && Wait)
            {
                for (var i = 0; i < MaxWaitTimes && !lockAcquired; i++)
                {
                    Thread.Sleep(WaitMilliseconds);
                    lockAcquired = database.LockTake(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired)
            {
                throw Oops.Err(StatusCodes.Status409Conflict, ErrorMessage);
            }

            return new LockToken(lockService, lockKey, lockValue);
        }

        /// <summary>
        /// 释放锁（只用本次调用自己的 Key/Value 释放，避免误放他人的锁）
        /// </summary>
        private static async Task ReleaseLockAsync(LockToken? lockToken)
        {
            if (lockToken == null)
            {
                return;
            }

            await lockToken.Service.RedisDb.LockReleaseAsync(lockToken.Key, lockToken.Value);
        }

        /// <summary>
        /// 释放锁（同步）
        /// </summary>
        private static void ReleaseLock(LockToken? lockToken)
        {
            if (lockToken == null)
            {
                return;
            }

            lockToken.Service.RedisDb.LockRelease(lockToken.Key, lockToken.Value);
        }

        /// <summary>
        /// 根据模板和 Action 参数动态生成锁 Key
        /// </summary>
        private string BuildLockKeyFromTemplate(ActionExecutingContext context)
        {
            if (string.IsNullOrEmpty(Key))
                throw new InvalidOperationException("LockKeyTemplate 不能为空");

            var result = Key;

            // 匹配所有 {xxx} 占位符（如 data.Code、id）
            foreach (Match match in _placeholderRegex.Matches(Key))
            {
                var value = GetValueFromActionContext(context, match.Groups[1].Value);
                if (value == null)
                {
                    continue;
                }

                result = result.Replace(match.Value, value.ToString());
            }

            // 公共数据替换如 {UserId}、{TenantId} 等
            return ReplaceUserPlaceholders(result, context.HttpContext?.User);
        }

        /// <summary>
        /// 根据模板和方法参数动态生成锁 Key（AOP 代理层使用）
        /// </summary>
        private string BuildLockKeyFromTemplate(MethodInfo method, object[] args)
        {
            if (string.IsNullOrEmpty(Key))
                throw new InvalidOperationException("LockKeyTemplate 不能为空");

            var result = Key;

            // 匹配所有 {xxx} 占位符
            foreach (Match match in _placeholderRegex.Matches(Key))
            {
                var value = GetValueFromActionContext(args, match.Groups[1].Value);
                if (value == null)
                {
                    continue;
                }

                result = result.Replace(match.Value, value.ToString());
            }

            // 公共数据替换如 {UserId}、{TenantId} 等
            return ReplaceUserPlaceholders(result, App.HttpContext?.User);
        }

        /// <summary>
        /// 替换 {UserId}/{TenantId} 公共占位符。
        /// 直接从当前请求的 ClaimsPrincipal 取，不去依赖服务容器里的 UserContextService
        /// （Attribute 是单例，构造期取到的 scoped 实例并不是当前请求的实例）。
        /// </summary>
        private static string ReplaceUserPlaceholders(string template, ClaimsPrincipal? user)
        {
            if (!template.Contains("{UserId}") && !template.Contains("{TenantId}"))
            {
                return template;
            }

            var userId = user?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0";
            var tenantId = user?.FindFirst(TokenEnum.TenantId)?.Value ?? string.Empty;

            return template.Replace("{UserId}", userId)
                           .Replace("{TenantId}", tenantId);
        }

        /// <summary>
        /// 从 ActionExecutingContext 中根据路径表达式获取值
        /// 支持：参数名 或 参数名.属性.子属性
        /// </summary>
        private static object? GetValueFromActionContext(ActionExecutingContext context, string path)
        {
            var parts = path.Split('.');
            if (parts.Length == 0) return null;

            // 第一部分：参数名或路由值
            var paramName = parts[0];
            if (!context.ActionArguments.TryGetValue(paramName, out var currentObj))
            {
                // 尝试从路由数据中获取
                if (!context.RouteData.Values.TryGetValue(paramName, out var routeValue))
                    return null;

                currentObj = routeValue;
            }

            // 逐级解析属性（必须一路解析到底，不能在中间属性非空时就返回）
            for (var i = 1; i < parts.Length; i++)
            {
                if (currentObj == null) return null;

                var prop = currentObj.GetType().GetProperty(parts[i]);
                if (prop == null) return null;

                currentObj = prop.GetValue(currentObj);
            }

            return currentObj;
        }

        /// <summary>
        /// 从方法参数中根据路径表达式获取值（AOP 代理层使用）
        /// 支持：参数名 或 参数名.属性.子属性
        /// </summary>
        private static object? GetValueFromActionContext(object[] args, string path)
        {
            var parts = path.Split('.');
            if (parts.Length == 0) return null;

            foreach (var item in args)
            {
                var currentObj = item;

                // 逐级解析属性（必须一路解析到底，不能在中间属性非空时就返回）
                for (var i = 1; i < parts.Length; i++)
                {
                    if (currentObj == null) break;

                    var prop = currentObj.GetType().GetProperty(parts[i]);
                    if (prop == null)
                    {
                        currentObj = null;
                        break;
                    }

                    currentObj = prop.GetValue(currentObj);
                }

                if (currentObj != null)
                {
                    return currentObj;
                }
            }

            return null;
        }

        #endregion

        #region 事务相关

        /// <summary>
        /// 取当前请求作用域的 SqlSugar 客户端（避免从根容器拿共享实例）
        /// </summary>
        private static ISqlSugarClient GetDb()
        {
            var scopedProvider = App.HttpContext?.RequestServices;
            if (scopedProvider?.GetService(typeof(ISqlSugarClient)) is ISqlSugarClient scopedDb)
            {
                return scopedDb;
            }

            return App.GetService<ISqlSugarClient>();
        }

        /// <summary>
        /// 开启事务（异步），返回本次调用独占的连接；未开启事务时返回 null
        /// </summary>
        private async Task<ISqlSugarClient?> BeginTranAsync()
        {
            if (!Tran && !TranAll)
            {
                return null;
            }

            var db = GetDb();

            if (TranAll)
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
        /// 开启事务（同步）
        /// </summary>
        private ISqlSugarClient? BeginTran()
        {
            if (!Tran && !TranAll)
            {
                return null;
            }

            var db = GetDb();

            if (TranAll)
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
        private async Task CommitTranAsync(ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (TranAll)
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
        private void CommitTran(ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (TranAll)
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
        private void RollbackTran(ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (TranAll)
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
        private async Task RollbackTranAsync(ISqlSugarClient? db)
        {
            if (db == null)
            {
                return;
            }

            if (TranAll)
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

        #endregion
    }
}
