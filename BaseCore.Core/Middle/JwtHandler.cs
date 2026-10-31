
using Furion.AspNetCore.Extensions;
using Furion.Authorization;
using Furion.DataEncryption;
using Furion.FriendlyException;
using LogHelper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SqlSugar;
using System.Text;

namespace BaseCore.Core.Middle
{
    // 1. 继承 AppAuthorizeHandler 基类
    public class JwtHandler : AppAuthorizeHandler
    {
        private readonly IServiceScopeFactory _serviceScopeFactory;

        public JwtHandler(IServiceScopeFactory serviceScopeFactory)
        {
            _serviceScopeFactory = serviceScopeFactory;
        }

        /// <summary>
        /// 核心授权管道方法，重写此方法来添加自定义业务逻辑
        /// </summary>
        /// <param name="context">授权处理器上下文，包含用户、需求等信息</param>
        /// <param name="httpContext">当前请求的 HttpContext 对象，可获取请求、响应、用户信息等</param>
        /// <returns>true 表示授权通过，false 表示授权失败</returns>
        public override async Task<bool> PipelineAsync(AuthorizationHandlerContext context, DefaultHttpContext httpContext)
        {
            //Console.WriteLine($"PipelineAsync-{httpContext.TraceIdentifier}-{httpContext.Request.GetFullRequestUrl()}-{httpContext.Request.Method}-{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss:fff")}");

            // 1. 在这里直接放行所有 OPTIONS 预检请求
            if (httpContext.Request.Method == "OPTIONS")
            {
                return true; // 返回 true 表示授权通过
            }

            using var serviceScope = _serviceScopeFactory.CreateScope();
            var loginCacheService = serviceScope.ServiceProvider.GetRequiredService<LoginCacheService>();

            //var user = App.User;
            //var userId = HttpContextHelper.UserId;
            //var deviceType = HttpContextHelper.DeviceType;
            //var ip = HttpContextHelper.RequestIpv4;

            // 1. 获取旧Token
            string token = httpContext.Request.Headers[TokenEnum.Authorization].ToString().Replace("Bearer ", "");
            if (string.IsNullOrWhiteSpace(token))
            {
                token = httpContext.Request.Headers[TokenEnum.TokenHeader].ToString().Replace("Bearer ", "");
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new AppFriendlyException("未提供访问令牌", StatusCodes.Status401Unauthorized);
            }

            // 2.获取新Token
            var newToken = httpContext.Response.Headers[TokenEnum.TokenHeader].ToString().Replace("Bearer ", "");
            var newRfToken = httpContext.Response.Headers[TokenEnum.RfTokenHeader].ToString().Replace("Bearer ", "");
            var isNewToken = !string.IsNullOrWhiteSpace(newToken) && !newToken.Equals(token); // 是否新Token

            if (!isNewToken)
            {
                // 3. 验证JWT格式和签名
                // 使用 Validate 方法验证Token
                var (isValid, jsonWebToken, validationResult) = JWTEncryption.Validate(token);
                if (!isValid)
                {
                    // Token无效或已过期
                    if (validationResult?.Exception is SecurityTokenExpiredException)
                    {
                        // 清除Redis的缓存和在线表
                        await loginCacheService.DelLoginCache();
                        throw new AppFriendlyException("Token已过期，请重新登录", StatusCodes.Status401Unauthorized);
                    }
                    // 清除Redis的缓存和在线表
                    await loginCacheService.DelLoginCache();
                    throw new AppFriendlyException("无效的Token，请重新登录", StatusCodes.Status401Unauthorized);
                }
            }

            if (isNewToken)
            {
                token = newToken;
            }

            // 校验Token在Redis缓存是否有效，已经登出或被挤掉的操作
            var isRedisExist = await loginCacheService.CheckIsLoginAsync();
            if (!isRedisExist)
            {
                throw new AppFriendlyException("授权已失效，请重新登录", StatusCodes.Status401Unauthorized);
            }

            // 检查在线用户是否还在线，不在线直接报错
            var cacheData = await loginCacheService.GetLoginCacheAsync<LoginCacheDto>();
            if (cacheData == null)
            {
                throw new AppFriendlyException("授权已失效，请重新登录", StatusCodes.Status401Unauthorized);
            }
            var onlineData = await loginCacheService.GetOnlineById(cacheData.OnlineId);
            if (onlineData == null)
            {
                throw new AppFriendlyException("授权已失效，请重新登录", StatusCodes.Status401Unauthorized);
            }

            // 校验Token和当前缓存、在线信息是否匹配，避免Token被盗用后刷新成功的情况
            if (cacheData.Token != token || onlineData.Token != token)
            {
                throw Oops.Oh("无效的Token，请重新登录！");
            }

            // 4. 接口级授权：平台接口隔离 + 权限码校验
            AuthorizeEndpoint(httpContext, cacheData);

            // 刷新Redis Token有效期
            if (!isNewToken)
            {
                await loginCacheService.ReSetLoginCacheTTL();
            }

            return true;
        }

        /// <summary>
        /// 【可选重写】完全接管授权流程，通常用于实现自动刷新Token等高级功能
        /// </summary>
        public override async Task HandleAsync(AuthorizationHandlerContext context, DefaultHttpContext httpContext)
        {
            //Console.WriteLine($"HandleAsync-{httpContext.Request.GetFullRequestUrl()}-{httpContext.Request.Method}-{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss:fff")}");

            //Console.WriteLine($"IsAuthenticated: {context?.User.Identity?.IsAuthenticated}");
            //Console.WriteLine($"Identity Name: {context?.User.Identity?.Name}");

            // 1. 获取 Authorization 头中的 AccessToken
            var accessToken = JWTEncryption.GetJwtBearerToken(httpContext);
            if (!string.IsNullOrEmpty(accessToken))
            {
                // 2. 验证 AccessToken 是否有效（未过期、签名正确）
                var (isValid, jsonWebToken, validationResult) = JWTEncryption.Validate(accessToken);
                if (isValid)
                {
                    // 校验是否是刷新Token
                    // 3. 检测是否为 RefreshToken（特征：无用户信息，但有 f,e,s,l,k）
                    bool isRefreshToken = jsonWebToken.Claims.Any(c => c.Type == "f") &&
                                          jsonWebToken.Claims.Any(c => c.Type == "e") &&
                                          jsonWebToken.Claims.Any(c => c.Type == "s") &&
                                          jsonWebToken.Claims.Any(c => c.Type == "l") &&
                                          jsonWebToken.Claims.Any(c => c.Type == "k");

                    // 或者更稳健：检查是否存在业务必须的 Claim（比如 UserId）
                    bool hasValue = jsonWebToken.Claims.Any(c => c.Type == TokenEnum.TenantId);

                    if (isRefreshToken || !hasValue)
                    {
                        throw new AppFriendlyException("禁止使用刷新令牌访问", StatusCodes.Status403Forbidden);
                    }

                    // Token 有效，直接进入您的自定义授权管道（PipelineAsync）
                    await AuthorizeHandleAsync(context);
                    return;
                }
                else
                {
                    // 调用 Furion 内置的自动刷新Token方法
                    // 如果Token需要且成功被刷新，RefreshToken 会为 true
                    if (JWTEncryption.AutoRefreshToken(context, httpContext, JWTConfigHelper.ExpiredTime,
                        refreshTokenExpiredTime: JWTConfigHelper.RedisExpiredTime, onRefreshing: onRefreshing))
                    {
                        // Token 刷新成功后，继续执行后续的授权管道（即上面的 PipelineAsync 方法）
                        await AuthorizeHandleAsync(context);
                    }
                    else
                    {
                        // 如果自动刷新失败（如 Refresh Token 也过期了），则直接标记授权失败
                        // context.Fail();
                        // throw new UnauthorizedAccessException("令牌无效，请登录后访问");
                        throw new AppFriendlyException("令牌无效，请登录后访问", StatusCodes.Status403Forbidden);
                    }
                }
            }
            else
            {
                // 未携带任何令牌：必须显式抛出。否则授权处理器不会标记失败，
                // 而 JwtBearer 的 OnChallenge 已用 HandleResponse() 抑制了默认响应，框架会返回 200 空响应，
                // 掩盖“未认证”状态（客户端与监控都会误判为成功）
                throw new AppFriendlyException("未提供访问令牌", StatusCodes.Status401Unauthorized);
            }
        }

        #region 接口级授权

        /// <summary>
        /// 接口级授权：
        /// 1）平台接口隔离——Plat* 控制器只允许持有平台身份令牌（IsPlatformUser）的请求访问；
        /// 2）权限码校验——按 “控制器:动作”（如 sys_user:add）比对登录缓存中的权限集合。
        /// 说明：该方法依赖 UseRouting 在 UseAuthentication 之前执行，否则 GetEndpoint() 为空。
        /// </summary>
        private static void AuthorizeEndpoint(DefaultHttpContext httpContext, LoginCacheDto cacheData)
        {
            var descriptor = httpContext.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (descriptor == null)
            {
                // 非控制器端点（健康检查、最小 API 等）没有控制器元数据，交由 Furion 默认策略处理
                return;
            }

            var controllerName = descriptor.ControllerName ?? string.Empty;
            var actionName = descriptor.ActionName ?? string.Empty;

            // 4.1 平台接口隔离：租户令牌不允许访问平台管理接口，避免跨身份越权
            if (AppSettingsConfigHelper.UsePlatApiIsolation
                && controllerName.StartsWith("Plat", StringComparison.OrdinalIgnoreCase)
                && !httpContext.User.HasClaim(TokenEnum.IsPlatformUser, "true"))
            {
                LogSaveHelper.LogSysData(
                    $"越权访问平台接口-用户{HttpContextHelper.UserId}-租户{HttpContextHelper.TenantId}",
                    $"JwtHandler.AuthorizeEndpoint{Environment.NewLine}控制器-{controllerName}.{actionName}{Environment.NewLine}路径-{httpContext.Request.Path}");

                throw new AppFriendlyException("当前登录身份无法访问平台管理接口", StatusCodes.Status403Forbidden);
            }

            if (!AppSettingsConfigHelper.UsePermissionCodeCheck || cacheData.IsSuperAdmin)
            {
                return;
            }

            if (IsPermissionCheckSkipped(controllerName))
            {
                return;
            }

            var permissionCode = BuildPermissionCode(controllerName, actionName);
            if (string.IsNullOrWhiteSpace(permissionCode))
            {
                // 无法按约定映射到权限码的动作（自定义动作名）不做拦截
                return;
            }

            if (cacheData.PermissionCodes is not null
                && cacheData.PermissionCodes.Any(x => string.Equals(x, permissionCode, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            LogSaveHelper.LogSysData(
                $"接口权限校验未通过-用户{HttpContextHelper.UserId}-租户{HttpContextHelper.TenantId}",
                $"JwtHandler.AuthorizeEndpoint{Environment.NewLine}权限码-{permissionCode}{Environment.NewLine}路径-{httpContext.Request.Path}{Environment.NewLine}已授权-{string.Join(",", cacheData.PermissionCodes ?? new List<string>())}");

            throw new AppFriendlyException($"未授权访问接口 {permissionCode}，请联系管理员授权", StatusCodes.Status403Forbidden);
        }

        /// <summary>
        /// 控制器是否跳过权限码校验（登录、注册等基础控制器）
        /// </summary>
        private static bool IsPermissionCheckSkipped(string controllerName)
        {
            var skipControllers = AppSettingsConfigHelper.PermissionCheckSkipControllers;
            return skipControllers is { Length: > 0 }
                   && skipControllers.Any(x => string.Equals(x, controllerName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 按约定把控制器+动作映射为权限码：“蛇形(控制器名):动作类别”
        /// 例如 SysUserController.Add → sys_user:add，SysRoleController.List → sys_role:list
        /// </summary>
        private static string? BuildPermissionCode(string controllerName, string actionName)
        {
            if (string.IsNullOrWhiteSpace(controllerName) || string.IsNullOrWhiteSpace(actionName))
            {
                return null;
            }

            var verb = actionName switch
            {
                "Get" or "GetAll" or "GetById" or "GetByMstId" or "GetList" or "GetPageList" or "List" => "list",
                "Add" or "AddMst" or "Adds" or "Create" or "Insert" or "Submit" => "add",
                "Modify" or "SaveMst" or "Upd" or "UpdMst" or "Update" or "Upds" => "upd",
                "Del" or "DelById" or "DelByIds" or "DelByMstId" or "Delete" or "Dels" or "Remove" => "del",
                _ => null
            };

            return verb is null ? null : $"{ToSnakeCase(controllerName)}:{verb}";
        }

        /// <summary>
        /// 大驼峰/帕斯卡命名转蛇形：SysUser → sys_user，SysUserPermission → sys_user_permission
        /// </summary>
        private static string ToSnakeCase(string name)
        {
            var builder = new StringBuilder(name.Length + 8);
            for (var i = 0; i < name.Length; i++)
            {
                var current = name[i];
                if (char.IsUpper(current))
                {
                    if (i > 0)
                    {
                        builder.Append('_');
                    }

                    builder.Append(char.ToLowerInvariant(current));
                }
                else
                {
                    builder.Append(current);
                }
            }

            return builder.ToString();
        }

        #endregion

        /// <summary>
        /// 刷新Token时的回调方法，可以在这里记录日志、更新数据库等操作
        /// accessToken, refreshAccessToken
        /// </summary>
        private Action<string, string> onRefreshing => (accessToken, refreshAccessToken) =>
        {
            // 建议：因为回调本身就是同步的，用常规方式记录日志没有问题
            try
            {
                try
                {
                    using var serviceScope = _serviceScopeFactory.CreateScope();
                    var loginCacheService = serviceScope.ServiceProvider.GetRequiredService<LoginCacheService>();

                    loginCacheService.UpdUserToken(accessToken, refreshAccessToken);
                    LogSaveHelper.LogSysData(
                        $"RfToken刷新-用户{HttpContextHelper.UserId}-{HttpContextHelper.DeviceType}",
                        $"JwtHandler.onRefreshing{Environment.NewLine}新Token-{accessToken}{Environment.NewLine}新RfToken{refreshAccessToken}"
                    );
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, $"RfToken刷新-用户{HttpContextHelper.UserId}-{HttpContextHelper.DeviceType}-onRefreshing异步更新失败:{accessToken}");
                    throw; // 继续抛出异常，让外层的保底机制捕获
                }
            }
            catch (Exception ex)
            {
                // 外层 try-catch 保底
                LogSaveHelper.LogSaveError(ex, $"JwtHandler.onRefreshing启动异步任务失败");
            }

        };

    }
}