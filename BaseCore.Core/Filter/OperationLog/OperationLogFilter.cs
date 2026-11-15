using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using BaseCore.Core.Logging.SystemLog;
using BaseCore.DBCore;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using Furion;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BaseCore.Core.Filter.OperationLog
{
    /// <summary>
    /// 管理端重要写操作的全局记录器。
    /// 平台管理端（/api/Plat*）与租户管理端（/api/Sys* 等）的写入动作执行后落一条 SYS_OPERATION_LOG，
    /// 记录模块、接口、动作、操作人、操作时间与结果，供「平台操作日志」「操作日志」两页查询。
    /// 只记录白名单动作（新增/修改/删除/状态变更/审核/初始化/生成/导入导出），读取接口不落日志。
    /// 记录失败只打日志，绝不影响业务接口本身。
    /// </summary>
    public sealed class OperationLogFilter : IAsyncActionFilter
    {
        /// <summary>响应头里的日志ID（界面 UiApiClient 读它，把「日志ID」拼进错误提示）</summary>
        public const string LogIdHeader = "X-Op-Log-Id";

        /// <summary>同一次请求的 HttpContext.Items 里存日志ID的键</summary>
        public const string LogIdItemKey = "BaseCore.OpLogId";

        /// <summary>
        /// 同一次请求的 HttpContext.Items 里存「本次接口要求的权限码」的键（由 JwtHandler 写入）。
        /// </summary>
        /// <remarks>
        /// 按钮菜单的 <c>PermissionCode</c> 就是它调用的接口权限码：这里拿本次请求的权限码去菜单表里
        /// 反查该按钮的「记录操作日志」开关，关掉就不再落操作日志。
        /// </remarks>
        public const string PermissionCodesItemKey = "BaseCore.RequestPermissionCodes";

        /// <summary>
        /// 请求头：前端回传「当前菜单里配置的名称」，落进 <see cref="SysOperationLog.BizModule"/>。
        /// </summary>
        /// <remarks>
        /// 服务端拿不到菜单树（菜单名可改、可按租户不同），只能由界面在发请求时带上来。
        /// 垃圾站（<c>/api/UiRecycle/*</c>）被所有网格页共用，没有这一列就不知道是谁做的高危操作。
        /// </remarks>
        public const string BizModuleHeader = "X-Op-BizModule";

        private static readonly Dictionary<string, string> ActionNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Add"] = "新增",
            ["Upd"] = "修改",
            ["Dels"] = "删除",
            ["SetStatus"] = "状态变更",
            ["Audit"] = "审核",
            ["InitBaseData"] = "初始化",
            ["Init"] = "初始化",
            ["Generate"] = "生成",
            ["Import"] = "导入",
            ["Export"] = "导出",
            ["Reset"] = "重置",
            // 垃圾站的「恢复」「永久删除」与各类开关保存：这些按钮不在菜单表里，
            // 不登记就完全没有日志（用户要求的关键操作可追溯）。
            ["Restore"] = "恢复",
            ["Purge"] = "永久删除",
            ["SetEnabled"] = "开关变更",
            // 页面级「保存」：平台配置（UiBranding.Save）、租户配置（UiBranding.SaveTenant）、
            // 回收站/打印/安全/登录/单点登录/日志保留这些设置页都走自定义动作名 Save，
            // 不登记的话保存成功不落日志（用户反馈的「tenant_cfg_upd 看不到记录」就是这个原因）。
            ["Save"] = "保存",
            ["SaveTenant"] = "保存",
        };

        /// <summary>按钮级「记录操作日志」开关的缓存（键 = 平台/租户 + 权限码，30 秒过期）</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Disabled, DateTime ExpireAt)> LogSwitchCache = new(StringComparer.OrdinalIgnoreCase);

        private static readonly TimeSpan LogSwitchCacheTtl = TimeSpan.FromSeconds(30);

        private static readonly Dictionary<string, string> Modules = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PlatTenant"] = "租户管理",
            ["PlatAdmin"] = "平台用户",
            ["PlatRole"] = "平台角色",
            ["PlatMenu"] = "平台菜单",
            ["PlatConfig"] = "平台配置",
            ["PlatOperationLog"] = "平台操作日志",
            ["PlatNumberRule"] = "平台流水号规则",
            ["SysUser"] = "用户管理",
            ["SysRole"] = "角色管理",
            ["SysMenu"] = "菜单管理",
            ["SysOrg"] = "组织管理",
            ["SysParam"] = "数据字典",
            ["SysNumberRule"] = "流水号规则",
            ["SysImportConfig"] = "导入配置",
            ["SysTenant"] = "租户资料",
            ["SysTenantConfig"] = "租户配置",
            ["SysOperationLog"] = "操作日志",
            // 垃圾站被所有网格页共用（恢复/永久删除），映射成可读名称，别让日志里只剩控制器名
            ["UiRecycle"] = "垃圾站",
            // 设置类页面：保存动作现在会落日志，模块列要给可读名称（否则只有 UiTenantSetting 这种控制器名）
            ["UiTenantSetting"] = "租户配置",
            ["UiPrintSetting"] = "打印设置",
            ["UiSecuritySetting"] = "安全设置",
            ["UiLoginSetting"] = "登录设置",
            ["UiDeviceSingleLogin"] = "单点登录",
            ["UiLogRetention"] = "日志保留",
        };

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var stopwatch = Stopwatch.StartNew();
            var executed = await next();
            stopwatch.Stop();

            try
            {
                var controller = context.RouteData.Values["controller"]?.ToString();
                var action = context.RouteData.Values["action"]?.ToString();
                if (string.IsNullOrWhiteSpace(controller) || string.IsNullOrWhiteSpace(action))
                {
                    return;
                }

                var httpContext = executed.HttpContext;
                var user = httpContext.User;

                // 未认证（登录接口等）不记录，避免把密码类参数写进日志
                if (user?.Identity?.IsAuthenticated != true)
                {
                    return;
                }

                var statusCode = ResolveStatusCode(executed);
                var isFailure = executed.Exception is not null || statusCode >= 400;

                var isPlatform = controller.StartsWith("Plat", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(user.FindFirst(TokenEnum.IsPlatformUser)?.Value, "true", StringComparison.OrdinalIgnoreCase);

                // 白名单动作（写操作）无论成败都记；白名单以外的接口只在失败时记一条，
                // 这样「接口报错了，界面给出的日志ID」一定能在操作日志里查到，而读接口正常时不刷屏。
                if (!ActionNames.TryGetValue(action, out var actionName))
                {
                    if (!isFailure)
                    {
                        return;
                    }

                    actionName = "调用失败";
                }
                else if (await IsLogSwitchOffAsync(httpContext, isPlatform))
                {
                    // 菜单管理里把这个按钮的「记录操作日志」关掉了：成功的写操作不再落日志
                    return;
                }

                var errorMessage = ResolveErrorMessage(executed);
                // 同一个控制器同时服务平台与租户两套配置：按动作名区分模块，日志里才看得出是哪边的保存
                var module = string.Equals(controller, "UiBranding", StringComparison.OrdinalIgnoreCase)
                    ? (string.Equals(action, "SaveTenant", StringComparison.OrdinalIgnoreCase) ? "租户配置" : "平台配置")
                    : Modules.TryGetValue(controller, out var mapped) ? mapped : controller;

                var log = new SysOperationLog
                {
                    // 主键必须自己生成：BaseEntity 的 Id 不是数据库自增，直接插入会用默认值 0，第二条起就撞主键（23505）
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    OperatedTime = DateTime.Now,
                    IsPlatform = isPlatform,
                    Module = module,
                    BizModule = ResolveBizModule(httpContext),
                    Controller = controller,
                    Action = action,
                    ActionName = actionName,
                    ApiPath = httpContext.Request.Path.Value,
                    HttpMethod = httpContext.Request.Method,
                    TargetId = ResolveTargetId(context.ActionArguments),
                    OperatorCode = user.FindFirst(ClaimTypes.Name)?.Value,
                    OperatorName = user.FindFirst(ClaimTypes.Name)?.Value,
                    ClientIp = httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString(),
                    IsSuccess = executed.Exception is null && statusCode < 400,
                    StatusCode = statusCode,
                    DurationMs = stopwatch.ElapsedMilliseconds,
                    ErrorMessage = Truncate(errorMessage, 500),
                    RequestSummary = BuildRequestSummary(context.ActionArguments),
                    TenantId = user.FindFirst(TokenEnum.TenantId)?.Value,
                    IsEnabled = true,
                    IsDeleted = false,
                };

                if (decimal.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var operatorId))
                {
                    log.CreatedId = operatorId;
                }

                // 日志写入走「日志写入通道」：默认直写库；消息模块启用时由 MqLogWriter 投进
                // basecore.log 队列异步落库（失败退死信，见 BaseCore.Messaging）。
                // 这里不直接依赖 Messaging，装配期替换实现即可，业务代码无需感知。
                var writer = ServiceResolver.Get<ISystemLogWriter>();
                if (writer is null)
                {
                    using var db = ConnInit.GetDbNew();
                    await db.Insertable(log).ExecuteCommandAsync();
                }
                else
                {
                    await writer.WriteOperationLogAsync(log);
                }

                // 把这一条日志的ID回传给调用方：接口报错时界面会显示「日志ID：…」，
                // 用户拿这个ID到「操作日志」按「消息ID」一查，就能看到这次调用的接口、参数摘要与错误原因。
                httpContext.Items[LogIdItemKey] = log.Id;
                TrySetLogIdHeader(httpContext, log.Id);
            }
            catch (Exception ex)
            {
                // 日志记录失败不能影响业务接口
                Console.WriteLine($"[OperationLog] 写入操作日志失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 判断本次请求命中的按钮是否关掉了「记录操作日志」。
        /// </summary>
        /// <remarks>
        /// 权限码由 <c>JwtHandler</c> 解析后写进 <see cref="PermissionCodesItemKey"/>；
        /// 拿这串码去菜单表里找按钮（权限码唯一），任一按钮显式关掉即跳过。
        /// 查不到按钮（如垃圾站这类没有菜单承载的接口）按开启处理；查询失败也只降级为「照常记录」。
        /// </remarks>
        private static async Task<bool> IsLogSwitchOffAsync(HttpContext httpContext, bool isPlatform)
        {
            if (httpContext.Items.TryGetValue(PermissionCodesItemKey, out var raw) is false
                || raw is not IEnumerable<string> codes)
            {
                return false;
            }

            var wanted = codes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (wanted.Count == 0)
            {
                return false;
            }

            try
            {
                // 先看缓存：写操作不频繁，但同一次页面操作常连发几条，缓存 30 秒足够
                var missing = new List<string>();
                var now = DateTime.UtcNow;
                foreach (var code in wanted)
                {
                    var key = (isPlatform ? "plat:" : "sys:") + code;
                    if (LogSwitchCache.TryGetValue(key, out var cached) && cached.ExpireAt > now)
                    {
                        if (cached.Disabled)
                        {
                            return true;
                        }

                        continue;
                    }

                    missing.Add(code);
                }

                if (missing.Count == 0)
                {
                    return false;
                }

                using var db = ConnInit.GetDbNew();
                var disabledCodes = isPlatform
                    ? await db.Queryable<PlatMenu>().NotDel()
                        .Where(x => x.Type == SysMenuEnum.Button && !x.IsLogOperation && missing.Contains(x.PermissionCode!))
                        .Select(x => x.PermissionCode)
                        .ToListAsync()
                    : await db.Queryable<SysMenu>().NotDel()
                        .Where(x => x.Type == SysMenuEnum.Button && !x.IsLogOperation && missing.Contains(x.PermissionCode!))
                        .Select(x => x.PermissionCode)
                        .ToListAsync();

                var disabled = new HashSet<string>(disabledCodes.Where(x => !string.IsNullOrWhiteSpace(x))!, StringComparer.OrdinalIgnoreCase);
                var expireAt = DateTime.UtcNow.Add(LogSwitchCacheTtl);
                foreach (var code in missing)
                {
                    LogSwitchCache[(isPlatform ? "plat:" : "sys:") + code] = (disabled.Contains(code), expireAt);
                }

                return wanted.Any(disabled.Contains);
            }
            catch (Exception ex)
            {
                // 降级：读不到开关就照常记录（宁可多记一条，也不要漏记关键操作）
                Console.WriteLine($"[OperationLog] 读取按钮操作日志开关失败：{ex.Message}");
                return false;
            }
        }

        /// <summary>把日志ID写进响应头；响应已经开始（流式/文件下载）时写不了，忽略即可</summary>

        private static void TrySetLogIdHeader(HttpContext context, decimal logId)
        {
            try
            {
                if (context.Response.HasStarted)
                {
                    return;
                }

                context.Response.Headers[LogIdHeader] = logId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[OperationLog] 回写日志ID失败：{ex.Message}");
            }
        }

        private static int ResolveStatusCode(ActionExecutedContext executed)
        {
            if (executed.Exception is not null)
            {
                return 500;
            }

            return executed.Result switch
            {
                ObjectResult { StatusCode: not null } objectResult => objectResult.StatusCode.Value,
                ObjectResult => 200,
                StatusCodeResult statusCodeResult => statusCodeResult.StatusCode,
                _ => 200,
            };
        }

        /// <summary>
        /// 业务模块：前端随请求回传的「当前菜单名称」（头 <see cref="BizModuleHeader"/>）。
        /// </summary>
        /// <remarks>
        /// 取不到（接口令牌、定时任务、非界面调用）就留空——日志的「模块」列仍然有控制器推导值兜底，
        /// 不要用控制器名硬填，否则又回到「看不出是哪个页面」的老问题。
        /// HTTP 头只允许 ASCII，所以界面发过来的是百分号编码的中文菜单名（<c>Uri.EscapeDataString</c>），这里还原。
        /// </remarks>
        private static string? ResolveBizModule(HttpContext httpContext)
        {
            if (!httpContext.Request.Headers.TryGetValue(BizModuleHeader, out var values))
            {
                return null;
            }

            var value = values.ToString().Trim();
            if (value.Length == 0)
            {
                return null;
            }

            try
            {
                value = Uri.UnescapeDataString(value);
            }
            catch (Exception)
            {
                // 不是合法的百分号编码就按原文记录，日志不该因为这条头失败
            }

            return Truncate(value, 100);
        }

        private static string? ResolveErrorMessage(ActionExecutedContext executed)
        {
            if (executed.Exception is not null)
            {
                return executed.Exception.Message;
            }

            return executed.Result is ObjectResult { StatusCode: >= 400 } objectResult
                ? objectResult.Value?.ToString()
                : null;
        }

        private static string? ResolveTargetId(IDictionary<string, object?> arguments)
        {
            foreach (var key in new[] { "id", "ids" })
            {
                if (arguments.TryGetValue(key, out var value) && value is not null)
                {
                    return Truncate(value.ToString(), 200);
                }
            }

            // 参数是 IdsRequest / 单据 DTO 时，从对象上的 Ids / Id 属性取目标主键
            foreach (var value in arguments.Values)
            {
                if (value is null)
                {
                    continue;
                }

                var type = value.GetType();
                if (type.GetProperty("Ids")?.GetValue(value) is System.Collections.IEnumerable ids and not string)
                {
                    var joined = string.Join(",", ids.Cast<object?>().Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)));
                    if (!string.IsNullOrEmpty(joined))
                    {
                        return Truncate(joined, 200);
                    }
                }

                if (type.GetProperty("Id")?.GetValue(value) is { } id && id.ToString() != "0")
                {
                    return Truncate(id.ToString(), 200);
                }
            }

            return null;
        }

        private static string? BuildRequestSummary(IDictionary<string, object?> arguments)
        {
            if (arguments.Count == 0)
            {
                return null;
            }

            var parts = new List<string>();
            foreach (var (key, value) in arguments)
            {
                if (value is null || IsSensitive(key))
                {
                    continue;
                }

                var text = Serialize(value);
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                parts.Add($"{key}={Truncate(text, 200)}");
            }

            return parts.Count == 0 ? null : Truncate(string.Join("; ", parts), 500);
        }

        private static bool IsSensitive(string key)
        {
            string[] keywords = ["password", "pwd", "token", "secret", "captcha"];
            return keywords.Any(keyword => key.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        private static string? Serialize(object value)
        {
            try
            {
                return value is string text ? text : JsonSerializer.Serialize(value);
            }
            catch
            {
                return value.ToString();
            }
        }

        private static string? Truncate(string? text, int maxLength)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            return text.Length <= maxLength ? text : text[..maxLength];
        }
    }
}
