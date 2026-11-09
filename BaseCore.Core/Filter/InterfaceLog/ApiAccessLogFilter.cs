using System;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading.Tasks;
using BaseCore.Core.Logging.SystemLog;
using BaseCore.DBCore;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using Furion;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BaseCore.Core.Filter.InterfaceLog
{
    /// <summary>
    /// 外部接口（API Token）访问日志记录器。
    /// 只要请求是用 API Token 认证进来的（JwtHandler 认证时写了 <c>api_token</c> 这条 claim），
    /// 动作执行完就往 API_ACCESS_LOG 落一条：请求方法、路径、状态码、耗时、来源 IP、令牌编码、租户。
    /// 管理端界面自己的调用（JWT）不记——那是「操作日志」的事，混进来会把外部对接的日志淹掉。
    /// 记录失败只打控制台日志，绝不影响业务接口本身。
    /// </summary>
    public sealed class ApiAccessLogFilter : IAsyncActionFilter
    {
        /// <summary>JwtHandler 用 API Token 认证成功时写入的 claim（值是令牌编码）</summary>
        public const string TokenClaimType = "api_token";

        /// <summary>JwtHandler 用 API Token 认证成功时写入的 claim（值是令牌名称）</summary>
        public const string TokenNameClaimType = "api_token_name";

        /// <summary>写入接口访问日志（固定表 API_ACCESS_LOG，与「日志管理」页对应）</summary>
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var httpContext = context.HttpContext;
            var user = httpContext.User;
            var tokenCode = user?.FindFirst(TokenClaimType)?.Value;
            var tokenName = user?.FindFirst(TokenNameClaimType)?.Value;

            // 不是令牌调用（管理端界面、租户内部接口）直接放行，不产生访问日志
            if (string.IsNullOrWhiteSpace(tokenCode))
            {
                await next();
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            var executed = await next();
            stopwatch.Stop();

            try
            {
                var log = new ApiAccessLog
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    Method = httpContext.Request.Method,
                    Path = httpContext.Request.Path.Value,
                    StatusCode = ResolveStatusCode(executed),
                    DurationMs = stopwatch.ElapsedMilliseconds,
                    ClientIp = httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString(),
                    // 令牌调用没有「用户账号」，这里存令牌编码，和 TokenCode 一起便于从账号维度一起筛
                    UserCode = tokenCode,
                    TokenCode = tokenCode,
                    TokenName = string.IsNullOrWhiteSpace(tokenName) ? null : tokenName,
                    TenantId = user?.FindFirst(TokenEnum.TenantId)?.Value,
                    OrgId = 0,
                    IsEnabled = true,
                    IsDeleted = false
                };

                if (decimal.TryParse(user?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var createdId))
                {
                    // 令牌的创建人：日志归属到「谁签发的这个令牌」
                    log.CreatedId = createdId;
                }

                // 与操作日志一致：默认直写库，消息模块启用时改为投递 basecore.log 队列异步落库
                var writer = ServiceResolver.Get<ISystemLogWriter>();
                if (writer is null)
                {
                    using var db = ConnInit.GetDbNew();
                    await db.Insertable(log).ExecuteCommandAsync();
                }
                else
                {
                    await writer.WriteAccessLogAsync(log);
                }
            }
            catch (Exception ex)
            {
                // 日志记录失败不能影响业务接口
                Console.WriteLine($"[ApiAccessLog] 写入接口访问日志失败：{ex.Message}");
            }
        }

        /// <summary>从执行结果推状态码：抛异常按 500，控制器返回的状态码优先，其余按 200</summary>
        private static int ResolveStatusCode(ActionExecutedContext executed)
        {
            if (executed.Exception is not null && !executed.ExceptionHandled)
            {
                return 500;
            }

            return executed.Result switch
            {
                ObjectResult objectResult => objectResult.StatusCode ?? 200,
                StatusCodeResult statusCodeResult => statusCodeResult.StatusCode,
                _ => 200
            };
        }
    }
}
