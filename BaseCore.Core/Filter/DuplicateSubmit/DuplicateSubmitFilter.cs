using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BaseCore.Core.Filter.DuplicateSubmit
{
    /// <summary>
    /// 在途请求去重：同一个用户、同一个接口、同一份请求体，在锁窗口内只放行第一个。
    /// </summary>
    /// <remarks>
    /// 要解决的问题是「按钮连点 / 浏览器重复提交」：界面上的防抖只能挡住点击，
    /// 挡不住同一条电路里两个按钮同时触发、也挡不住用户开两个标签页同时点「保存」。
    /// 那些请求会真的并发进到业务代码里，出现「同一份数据插两条」「流水号被扣两次」
    /// 「审核状态被覆盖」这类脏数据。
    /// <para>
    /// 实现要点：
    /// ① 只拦写操作（POST/PUT/DELETE/PATCH），查询（GET/HEAD）永不去重；
    /// ② 键 = 用户 + 租户 + 方法 + 路径 + 请求体哈希，请求体相同才算重复，不同内容（比如批量导入的不同分片）不受影响；
    /// ③ 抢锁用 Redis <c>SET NX EX</c>，多实例部署同样有效（不是进程内字典）；
    /// ④ 释放锁用「值匹配才删」的 Lua，避免把自己超时后别人拿到的锁删掉；
    /// ⑤ <b>失败开放</b>：Redis 不可用、序列化失败等一律放行，去重是增强能力，不能把业务挡死。
    /// </para>
    /// </remarks>
    public sealed class DuplicateSubmitFilter : IAsyncActionFilter
    {
        /// <summary>去重键前缀（放在 LoginDb，和登录缓存同库，便于按前缀统一清理）</summary>
        public const string RedisKeyPrefix = "dup:submit:";

        /// <summary>锁窗口：一次请求最长按 15 秒计算，超时自动释放，防止请求中断把键永久占住</summary>
        public const int WindowSeconds = 15;

        /// <summary>重复提交时返回给界面的提示</summary>
        public const string DuplicateMessage = "操作正在处理中，请勿重复提交。";

        /// <summary>这些请求内容类型只能串行到内存流，不参与去重（上传、二进制流）</summary>
        private static readonly string[] SkipContentTypePrefixes = ["multipart/", "application/octet-stream"];

        /// <summary>
        /// 只有「写动作」才去重。
        /// </summary>
        /// <remarks>
        /// 本项目大量「读」接口也是 POST（<c>Load</c>、<c>List</c>、<c>Resolve</c>、<c>Alive</c> ……），
        /// 如果按方法一刀切，同一个页面开两个标签页、或一次页面加载并发拉两次同样的设置，
        /// 就会被判成重复提交而返回 429——那才是真正的故障。
        /// 所以这里按动作名做白名单：只有确定会落库/改状态的动作才拦。
        /// </remarks>
        private static readonly string[] WriteActionKeywords =
        [
            "add", "create", "insert", "update", "edit", "save",
            "delete", "remove", "import", "upload",
            "set", "audit", "enable", "disable", "reset", "rename",
            "generate", "offline", "kick", "bind", "unbind",
            "assign", "approve", "reject", "init", "sync", "move",
            "sort", "change", "revoke", "copy", "batch"
        ];

        /// <summary>释放锁：只有值仍是自己那次请求时才删除</summary>
        private const string ReleaseLua = @"
            if redis.call('GET', KEYS[1]) == ARGV[1] then
                return redis.call('DEL', KEYS[1])
            end
            return 0
        ";

        /// <summary>请求体序列化选项：不做驼峰转换，保证同一对象每次都得到同样的字符串</summary>
        private static readonly JsonSerializerOptions BodyJsonOptions = new()
        {
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        /// <inheritdoc />
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var httpContext = context.HttpContext;
            if (!ShouldCheck(context))
            {
                await next();
                return;
            }

            var logger = httpContext.RequestServices.GetRequiredService<ILogger<DuplicateSubmitFilter>>();

            // 请求体哈希算不出来（含流、序列化失败）就不去重，直接放行
            var bodyHash = ComputeBodyHash(context);
            if (bodyHash is null)
            {
                await next();
                return;
            }

            var key = BuildRedisKey(httpContext, bodyHash);

            IDatabase? database;
            try
            {
                database = httpContext.RequestServices.GetService<IConnectionMultiplexer>()?.GetDatabase(AppSettingsConfigHelper.LoginDb);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "去重：获取 Redis 连接失败，本次请求不做去重（{Path}）", httpContext.Request.Path);
                await next();
                return;
            }

            if (database is null)
            {
                await next();
                return;
            }

            var owner = Guid.NewGuid().ToString("N");
            var acquired = false;
            try
            {
                acquired = await database.StringSetAsync(key, owner, TimeSpan.FromSeconds(WindowSeconds), When.NotExists);
            }
            catch (Exception exception)
            {
                // Redis 抖动不能把业务挡死：去重失败就按「没抢到锁」的反面处理，也就是放行
                logger.LogWarning(exception, "去重：抢锁失败，本次请求不做去重（{Path}）", httpContext.Request.Path);
                await next();
                return;
            }

            if (!acquired)
            {
                logger.LogInformation("去重：拦截重复提交 {Method} {Path}（用户 {User}）",
                    httpContext.Request.Method, httpContext.Request.Path, ResolveUserId(httpContext));
                context.Result = BuildDuplicateResult();
                return;
            }

            try
            {
                await next();
            }
            finally
            {
                try
                {
                    await database.ScriptEvaluateAsync(ReleaseLua, new RedisKey[] { key }, new RedisValue[] { owner });
                }
                catch (Exception exception)
                {
                    // 释放失败无所谓：键最多占用 WindowSeconds 秒，下一次提交自然会被放行
                    logger.LogDebug(exception, "去重：释放锁失败（{Key}），等它自然过期", key);
                }
            }
        }

        /// <summary>是否需要参与去重：写方法、非上传流、没标 <see cref="DisableDuplicateSubmitAttribute"/></summary>
        private static bool ShouldCheck(ActionExecutingContext context)
        {
            var request = context.HttpContext.Request;

            // 查询类请求永远不去重：同一用户同时打开两个页面查同样的列表是完全正常的操作
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
            {
                return false;
            }

            var contentType = request.ContentType;
            if (!string.IsNullOrWhiteSpace(contentType)
                && SkipContentTypePrefixes.Any(prefix => contentType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            return IsWriteLike(context) && !IsDisabled(context);
        }

        /// <summary>
        /// 是否是「会改数据」的动作：按动作名（或路径最后一段）匹配 <see cref="WriteActionKeywords"/>。
        /// </summary>
        private static bool IsWriteLike(ActionExecutingContext context)
        {
            var actionName = context.ActionDescriptor.RouteValues.TryGetValue("action", out var routeAction)
                ? routeAction
                : null;

            if (string.IsNullOrWhiteSpace(actionName))
            {
                var segments = context.HttpContext.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
                actionName = segments is { Length: > 0 } ? segments[^1] : string.Empty;
            }

            var name = actionName!.ToLowerInvariant();
            return WriteActionKeywords.Any(keyword => name.Contains(keyword, StringComparison.Ordinal));
        }

        /// <summary>动作或控制器上标了 <see cref="DisableDuplicateSubmitAttribute"/> 就跳过</summary>
        private static bool IsDisabled(ActionExecutingContext context)
        {
            if (context.ActionDescriptor.EndpointMetadata?.OfType<DisableDuplicateSubmitAttribute>().Any() == true)
            {
                return true;
            }

            if (context.ActionDescriptor is ControllerActionDescriptor descriptor)
            {
                return descriptor.MethodInfo.GetCustomAttributes(typeof(DisableDuplicateSubmitAttribute), true).Length > 0
                       || descriptor.ControllerTypeInfo.GetCustomAttributes(typeof(DisableDuplicateSubmitAttribute), true).Length > 0;
            }

            return false;
        }

        /// <summary>
        /// 计算请求体哈希：把动作参数（排除令牌、表单文件、流、HttpContext 这类无意义或不可序列化的参数）序列化后取 SHA256。
        /// </summary>
        /// <returns>哈希值；含不可序列化内容时返回 <c>null</c> 表示「不做去重」</returns>
        private static string? ComputeBodyHash(ActionExecutingContext context)
        {
            var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, value) in context.ActionArguments)
            {
                if (value is null)
                {
                    arguments[name] = null;
                    continue;
                }

                // 这些参数与业务内容无关，或者根本没法序列化
                if (value is CancellationToken
                    or IFormFile
                    or IFormFileCollection
                    or Stream
                    or HttpContext
                    or ClaimsPrincipal
                    or System.Security.Claims.ClaimsIdentity)
                {
                    return null;
                }

                arguments[name] = value;
            }

            if (arguments.Count == 0)
            {
                // 没有任何参数（例如「记录一次心跳」）：整条路径就代表请求内容
                return Convert.ToHexString(SHA256.HashData("{}"u8.ToArray()));
            }

            try
            {
                var json = JsonSerializer.Serialize(arguments, BodyJsonOptions);
                return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>去重键：前缀:租户:用户:方法:路径:请求体哈希（整键再套应用前缀，见 AppKeyScope）</summary>
        private static RedisKey BuildRedisKey(HttpContext httpContext, string bodyHash)
        {
            var principal = ResolvePrincipal(httpContext);

            var tenantId = principal?.FindFirst(TokenEnum.TenantId)?.Value;
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                tenantId = "anon";
            }

            var userId = ResolveUserId(httpContext);

            var path = httpContext.Request.Path.Value?.ToLowerInvariant() ?? "/";

            // 2026-11：同机多应用共用一个 Redis 时，匿名请求的键只按 IP+路径区分，
            // 两个应用的同名接口会互相把对方挡成「重复提交」，所以整键要带应用前缀。
            return AppKeyScope.Scope($"{RedisKeyPrefix}{tenantId}:{userId}:{httpContext.Request.Method.ToUpperInvariant()}:{path}:{bodyHash}");
        }

        /// <summary>
        /// 取当前身份：优先 <see cref="HttpContext.User"/>，框架自定义鉴权没回填时退到 Furion 的 <c>App.User</c>。
        /// </summary>
        private static ClaimsPrincipal? ResolvePrincipal(HttpContext httpContext)
        {
            var user = httpContext.User;
            if (user?.Identity?.IsAuthenticated == true)
            {
                return user;
            }

            return App.User;
        }

        /// <summary>用户标识：优先用令牌里的用户主键，匿名请求退化为客户端 IP</summary>
        private static string ResolveUserId(HttpContext httpContext)
        {
            var userId = ResolvePrincipal(httpContext)?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrWhiteSpace(userId))
            {
                return userId;
            }

            return "ip-" + (httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown");
        }

        /// <summary>重复提交时的响应：429 + 统一信封，界面据此提示「操作正在处理中」</summary>
        private static IActionResult BuildDuplicateResult()
        {
            return new ObjectResult(new
            {
                succeeded = false,
                code = StatusCodes.Status429TooManyRequests,
                message = DuplicateMessage,
                data = (object?)null
            })
            {
                StatusCode = StatusCodes.Status429TooManyRequests
            };
        }
    }
}
