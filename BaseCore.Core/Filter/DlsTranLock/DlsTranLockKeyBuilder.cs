using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace BaseCore
{
    /// <summary>
    /// 锁 Key 的占位符解析（从特性上的模板 + 调用参数算出最终 Key）。
    /// <para>
    /// 支持两种取值来源：
    /// <list type="bullet">
    /// <item><description>API 接口层：从 <see cref="ActionExecutingContext.ActionArguments"/>、路由值取</description></item>
    /// <item><description>AOP 代理层：从代理拦下来的方法参数取</description></item>
    /// </list>
    /// 另外统一替换 <c>{UserId}</c> / <c>{TenantId}</c> 两个公共占位符。
    /// </para>
    /// </summary>
    internal static class DlsTranLockKeyBuilder
    {
        private static readonly Regex _placeholderRegex = new Regex(@"\{([^}]+)\}", RegexOptions.Compiled);

        /// <summary>
        /// 根据模板和 Action 参数动态生成锁 Key（API 接口层）
        /// </summary>
        internal static string FromActionContext(string template, ActionExecutingContext context)
        {
            if (string.IsNullOrEmpty(template))
            {
                throw new InvalidOperationException("LockKeyTemplate 不能为空");
            }

            var result = template;

            // 匹配所有 {xxx} 占位符（如 data.Code、id）
            foreach (Match match in _placeholderRegex.Matches(template))
            {
                var value = GetValueFromActionArguments(context, match.Groups[1].Value);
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
        internal static string FromMethodArgs(string template, object[] args)
        {
            if (string.IsNullOrEmpty(template))
            {
                throw new InvalidOperationException("LockKeyTemplate 不能为空");
            }

            var result = template;

            // 匹配所有 {xxx} 占位符
            foreach (Match match in _placeholderRegex.Matches(template))
            {
                var value = GetValueFromMethodArgs(args, match.Groups[1].Value);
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
        private static object? GetValueFromActionArguments(ActionExecutingContext context, string path)
        {
            var parts = path.Split('.');
            if (parts.Length == 0)
            {
                return null;
            }

            // 第一部分：参数名或路由值
            var paramName = parts[0];
            if (!context.ActionArguments.TryGetValue(paramName, out var currentObj))
            {
                // 尝试从路由数据中获取
                if (!context.RouteData.Values.TryGetValue(paramName, out var routeValue))
                {
                    return null;
                }

                currentObj = routeValue;
            }

            // 逐级解析属性（必须一路解析到底，不能在中间属性非空时就返回）
            for (var i = 1; i < parts.Length; i++)
            {
                if (currentObj == null)
                {
                    return null;
                }

                var prop = currentObj.GetType().GetProperty(parts[i]);
                if (prop == null)
                {
                    return null;
                }

                currentObj = prop.GetValue(currentObj);
            }

            return currentObj;
        }

        /// <summary>
        /// 从方法参数中根据路径表达式获取值（AOP 代理层使用）
        /// 支持：参数名 或 参数名.属性.子属性
        /// </summary>
        private static object? GetValueFromMethodArgs(object[] args, string path)
        {
            var parts = path.Split('.');
            if (parts.Length == 0)
            {
                return null;
            }

            foreach (var item in args)
            {
                var currentObj = item;

                // 逐级解析属性（必须一路解析到底，不能在中间属性非空时就返回）
                for (var i = 1; i < parts.Length; i++)
                {
                    if (currentObj == null)
                    {
                        break;
                    }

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
    }
}
