
using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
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
using System.Collections.Concurrent;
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
        /// 令牌超时（分钟）解析结果缓存：缓存 15 秒。
        /// 够短 —— 在「系统配置 / 平台配置」里改完超时，最迟 15 秒后新签发的令牌就按新值；
        /// 又不必每个请求都去查一次 SYS_CONFIG（鉴权是每个请求都走的路径）。
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime ExpireAt, int Minutes)> JwtExpiredMinutesCache = new();

        /// <summary>
        /// 解析当前请求可用的令牌超时（分钟）。
        /// 优先级：本租户配置 → 平台配置（PLATFORM）→ jwt.json 的 JWTSettings:ExpiredTime。
        /// 配置成 0、负数、非数字都按「没配置」处理（需求：没有配置或 0 或配置错误时取服务配置文件）。
        /// </summary>
        private int ResolveJwtExpiredMinutes()
        {
            // 平台身份的令牌租户行为空，RuntimeSettingHelper 会按 PLATFORM 作用域查
            var tenantCode = HttpContextHelper.DataTenantId;
            var cacheKey = string.IsNullOrWhiteSpace(tenantCode) ? RuntimeSettingHelper.PlatformScope : tenantCode!;
            if (JwtExpiredMinutesCache.TryGetValue(cacheKey, out var hit) && hit.ExpireAt > DateTime.UtcNow)
            {
                return hit.Minutes;
            }

            var minutes = JWTConfigHelper.ExpiredTime;
            try
            {
                using var settingScope = _serviceScopeFactory.CreateScope();
                var settingDb = settingScope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
                minutes = RuntimeSettingHelper.ResolveJwtExpiredMinutes(settingDb, tenantCode);
            }
            catch (Exception ex)
            {
                // 读配置失败绝不能把已登录用户踢下线：一律回落到服务配置文件
                LogSaveHelper.LogSaveError(ex, "[降级] 解析 JWT 超时配置失败，回退 jwt.json 的 JWTSettings:ExpiredTime");
            }

            JwtExpiredMinutesCache[cacheKey] = (DateTime.UtcNow.AddSeconds(15), minutes);
            return minutes;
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

            // 2. 非 JWT 身份放行：管理后台（可选包 BaseCore.Admin）的页面请求用 Cookie 方案认证，
            //    令牌存在服务端会话里、根本不带 Authorization 头，若继续走下面的接口级授权只会得到 401。
            //    页面级的身份隔离（平台区/租户区）由界面自己的授权策略控制，接口仍然只认 JWT。
            //    注意：这里不能用 ClaimsIdentity.AuthenticationType 判断——Cookie 的 TicketSerializer
            //    反序列化时不会还原 AuthenticationType（恒为 null），只能用界面会话 claim 识别。
            if (httpContext.User?.Claims.Any(c => c.Type == TokenEnum.UiSessionId) == true)
            {
                return true;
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
                        throw new AppFriendlyException("Token已过期，请重新登录", StatusCodes.Status401Unauthorized);
                    }

                    // 这里绝对不能删登录缓存：删掉之后这个用户的所有后续请求都会变成
                    // 「授权已失效」，连刷新令牌那条路也一起废掉（表现为“登录没多久就一直提示令牌失效”）。
                    // 而且要删也是删“这个令牌对应的会话”，拿一个过期/伪造的令牌来请求就把当前会话清掉，
                    // 等于给了一个把别人踢下线的口子。真正的作废路径在 Logout、挤号、刷新超限里。
                    throw new AppFriendlyException("无效的Token，请重新登录", StatusCodes.Status401Unauthorized);
                }
            }

            if (isNewToken)
            {
                token = newToken;
            }

            // 校验会话是否有效：Redis 登录缓存是「会话是否有效」的唯一权威来源。
            // 这里只做一次 Redis 往返（GetLoginCacheAsync 返回 null 即代表已登出/被挤号/过期），
            // 不再额外调用 CheckIsLoginAsync 做 KeysExists 判断，也不再回查 SYS_ONLINE 在线表。
            //
            // 为什么可以去掉在线表回查：所有强制下线路径（登出 Logout、被同设备挤号、
            // RefreshToken 使用次数超限、Token 失效）都会在同一个方法里先删除登录缓存
            // （见 LoginCacheService.DelLoginCache / UpdUserToken），所以「缓存存在」本身
            // 已经等价于「会话未被作废」。SYS_ONLINE 只用于在线统计与审计，不参与鉴权，
            // 每条已认证请求都查一次数据库会把鉴权链路的成本放大到 DB 往返级别。
            var cacheData = await loginCacheService.GetLoginCacheAsync<LoginCacheDto>();
            if (cacheData == null)
            {
                throw new AppFriendlyException("授权已失效，请重新登录", StatusCodes.Status401Unauthorized);
            }

            // 校验Token和当前缓存是否匹配，避免Token被盗用后刷新成功的情况
            // 这里必须抛 401 而不是 Oops.Oh（后者是 400/500 业务异常）：界面客户端靠状态码判断“要不要弹重新登录”，
            // 拿不到 401 就只会显示一句红字提示，不会切换到登录页。
            if (!string.Equals(cacheData.Token, token, StringComparison.Ordinal))
            {
                throw new AppFriendlyException("无效的Token，请重新登录", StatusCodes.Status401Unauthorized);
            }

            // 4. 接口级授权：平台接口隔离 + 权限码校验 + 按钮可见性
            await AuthorizeEndpointAsync(httpContext, cacheData);

            // 刷新Redis Token有效期
            if (!isNewToken)
            {
                await loginCacheService.ReSetLoginCacheTTL();
            }

            // 「最后活跃时间」：每次已认证的接口调用都算一次活跃（刷新令牌那条路也会走到这里），
            // 由 LoginCacheService 用 Redis 做 60 秒节流后再写 SYS_ONLINE，既不每请求打库，
            // 也不至于让在线用户页的「最后活跃」一直停在登录时间上。
            await loginCacheService.TouchOnlineActivityAsync(cacheData.OnlineId);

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

            // 0. 外部接口访问授权（API Token）：先于 JWT 判定。
            //    外部系统带 X-Api-Token（或 Authorization: Bearer bcak_xxx）调用本系统接口时，
            //    按令牌的作用域（控制器:动作）授权，并把身份切成「令牌所属租户 + 创建人」，
            //    不再走 JWT / 登录缓存链路（外部系统没有登录会话）。
            if (await TryAuthorizeApiTokenAsync(context, httpContext))
            {
                return;
            }

            // 0. 管理后台界面身份放行：Cookie 方案只携带界面会话 claim，请求链路里没有 JWT，
            //    继续往下走必然抛“未提供访问令牌”，导致管理页面的每个请求都被打成 401。
            //    页面级隔离（平台区/租户区）由界面自己的授权策略负责，接口请求带的是 JWT，不受影响。
            if (httpContext.User?.Claims.Any(c => c.Type == TokenEnum.UiSessionId) == true)
            {
                return;
            }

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
                    // 超时优先取「系统配置 / 平台配置」里的 sys.jwtExpiredMinutes，没配置或配置非法时回落到 jwt.json
                    var jwtExpiredMinutes = ResolveJwtExpiredMinutes();
                    if (JWTEncryption.AutoRefreshToken(context, httpContext, jwtExpiredMinutes,
                        refreshTokenExpiredTime: JWTConfigHelper.RedisExpiredTime))
                    {
                        // 刷新成功后，必须先把新令牌写回登录缓存，再走授权管道。
                        // Furion 的 onRefreshing 回调是同步的，内部只能 Task.Run 异步更新缓存，
                        // 而紧接着的 PipelineAsync 会拿缓存里的 Token 与请求头里的新令牌比对，
                        // 异步写没完成就会撞成 401「无效的Token，请重新登录」（表现为“令牌刷新偶尔失效”）。
                        // 这里 await 一次，让“刷新 → 写缓存 → 鉴权”顺序确定。
                        var renewedToken = httpContext.Response.Headers[TokenEnum.TokenHeader].ToString().Replace("Bearer ", string.Empty);
                        var renewedRefreshToken = httpContext.Response.Headers[TokenEnum.RfTokenHeader].ToString().Replace("Bearer ", string.Empty);
                        if (!string.IsNullOrWhiteSpace(renewedToken))
                        {
                            using var renewScope = _serviceScopeFactory.CreateScope();
                            var renewCacheService = renewScope.ServiceProvider.GetRequiredService<LoginCacheService>();
                            await renewCacheService.UpdUserTokenAsync(renewedToken, renewedRefreshToken);
                        }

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

        #region 外部接口访问授权（API Token）

        /// <summary>
        /// 从请求头里取 API Token：
        /// <c>X-Api-Token: bcak_xxx</c>、<c>access-token: bcak_xxx</c>、<c>Authorization: Bearer bcak_xxx</c> 三种写法都认。
        /// 只认 <c>bcak_</c> 前缀，避免和 JWT 混淆（JWT 走原来的链路）。
        /// </summary>
        private static string? GetApiToken(HttpRequest request)
        {
            static string? Normalize(string? value)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return null;
                }

                var text = value.Trim();
                if (text.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    text = text["Bearer ".Length..].Trim();
                }

                return text.StartsWith(ApiTokenContract.Scheme, StringComparison.OrdinalIgnoreCase) ? text : null;
            }

            var token = Normalize(request.Headers["X-Api-Token"].ToString());
            if (token is not null)
            {
                return token;
            }

            token = Normalize(request.Headers[TokenEnum.TokenHeader].ToString());
            if (token is not null)
            {
                return token;
            }

            return Normalize(request.Headers[TokenEnum.Authorization].ToString());
        }

        /// <summary>
        /// API Token 授权：命中并放行返回 true；没有携带 API Token 返回 false（继续走 JWT）。
        /// </summary>
        /// <remarks>
        /// 放行时必须显式把身份写进 <c>httpContext.User</c>，并对所有需求调用 <c>Succeed</c>：
        /// 外部系统没有登录会话，<c>context.User</c> 是匿名身份，直接返回会让授权中间件判成未认证。
        /// 身份 = 「令牌所属租户 + 令牌绑定的运行账号」：业务表的 <c>CREATEDID/UPDATEDID</c>、
        /// 数据范围、操作日志操作人全部落在这个账号上，而不是签发令牌的管理员（那是两件事）。
        /// 没绑定运行账号的存量令牌回落到签发人（<c>CreatedId</c>），行为与历史一致。
        /// </remarks>
        private async Task<bool> TryAuthorizeApiTokenAsync(AuthorizationHandlerContext context, DefaultHttpContext httpContext)
        {
            var rawToken = GetApiToken(httpContext.Request);
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                return false;
            }

            using var serviceScope = _serviceScopeFactory.CreateScope();
            var apiTokens = serviceScope.ServiceProvider.GetRequiredService<IApiTokenAuthenticator>();

            var info = await apiTokens.ValidateAsync(rawToken);
            if (info == null)
            {
                // 明确 401：不要落到后面的「未提供访问令牌」，否则排查时会误以为是没带令牌
                throw new AppFriendlyException("API Token 无效、已过期或已停用", StatusCodes.Status401Unauthorized);
            }

            var ip = HttpContextHelper.RequestIpv4;
            if (!apiTokens.IsIpAllowed(info.AllowIps, ip))
            {
                throw new AppFriendlyException("当前来源 IP 不在该 API Token 的允许列表内", StatusCodes.Status403Forbidden);
            }

            var descriptor = httpContext.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            var controllerName = descriptor?.ControllerName ?? string.Empty;
            var actionName = descriptor?.ActionName ?? string.Empty;

            if (descriptor != null && !apiTokens.IsPathAllowed(info.Scopes, controllerName, actionName, httpContext.Request.Path))
            {
                throw new AppFriendlyException($"API Token 未被授权访问 {controllerName}:{actionName}", StatusCodes.Status403Forbidden);
            }

            var isPlatformToken = string.Equals(info.TenantId, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(info.TenantId);

            // 「定时任务令牌」（Scopes 里带 job:*）：调度服务按任务配置的 URL 调接口，目标控制器前缀无法预判，
            // 所以放它越过下面的「平台接口双向隔离」；IP 白名单、到期、启用状态与租户隔离都照旧生效。
            var isJobToken = apiTokens.HasJobScope(info.Scopes);

            // 平台接口隔离：只有平台身份的令牌能访问 Plat* 控制器
            if (AppSettingsConfigHelper.UsePlatApiIsolation
                && !isJobToken
                && controllerName.StartsWith("Plat", StringComparison.OrdinalIgnoreCase)
                && !isPlatformToken)
            {
                throw new AppFriendlyException("当前 API Token 无法访问平台管理接口", StatusCodes.Status403Forbidden);
            }

            // 反向隔离：平台令牌只能访问平台接口。
            // 平台令牌代表「平台侧对接方」（租户列表、租户审核、平台日志这类跨租户数据），
            // 一旦能调业务租户接口就等于绕过了租户隔离，所以这里必须挡死。
            if (AppSettingsConfigHelper.UsePlatApiIsolation
                && !isJobToken
                && isPlatformToken
                && !controllerName.StartsWith("Plat", StringComparison.OrdinalIgnoreCase))
            {
                throw new AppFriendlyException("平台 API Token 只能访问平台管理接口", StatusCodes.Status403Forbidden);
            }

            // 调用身份 = 运行账号（令牌代表谁写数据）；存量令牌没绑定就回落到签发人。
            // 注意不能直接用 CreatedId：那是「谁申请了令牌」，若把它当身份，业务表里就会写着管理员的名字。
            var runUserId = info.UserId > 0 ? info.UserId : info.CreatedId;
            var claims = new List<System.Security.Claims.Claim>
            {
                new(System.Security.Claims.ClaimTypes.NameIdentifier, runUserId > 0 ? runUserId.ToString() : "0"),
                new(TokenEnum.UserId, runUserId > 0 ? runUserId.ToString() : "0"),
                // 操作日志的「操作人/账号」取 ClaimTypes.Name：令牌调用时写成 token:{编码}，
                // 这样日志里既能区分「人直接操作」和「令牌代表账号操作」，也不会再是空白。
                new(System.Security.Claims.ClaimTypes.Name, $"token:{info.Code}"),
                new(TokenEnum.TenantId, info.TenantId ?? string.Empty),
                new(TokenEnum.IsPlatformUser, isPlatformToken ? "true" : "false"),
                new("api_token", info.Code ?? string.Empty),
                // 令牌名称一起带上：日志页要显示「令牌名称」列，光看编码不知道是哪个对接方
                new("api_token_name", info.Name ?? string.Empty),
                new("api_token_id", info.TokenId.ToString())
            };

            httpContext.User = new System.Security.Claims.ClaimsPrincipal(
                new System.Security.Claims.ClaimsIdentity(claims, "ApiToken"));

            // 调用统计（次数 + 最后使用时间）失败不影响业务调用
            await apiTokens.RecordUsageAsync(info.TokenId);

            foreach (var requirement in context.Requirements)
            {
                context.Succeed(requirement);
            }

            return true;
        }

        #endregion

        #region 接口级授权

        /// <summary>
        /// 接口级授权：
        /// 1）平台接口隔离——Plat* 控制器只允许持有平台身份令牌（IsPlatformUser）的请求访问；
        /// 2）权限码校验——按 “控制器:动作”（如 sys_user:add）比对登录缓存中的权限集合。
        /// 说明：该方法依赖 UseRouting 在 UseAuthentication 之前执行，否则 GetEndpoint() 为空。
        /// </summary>
        private static async Task AuthorizeEndpointAsync(DefaultHttpContext httpContext, LoginCacheDto cacheData)
        {
            var descriptor = httpContext.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (descriptor == null)
            {
                // 非控制器端点（健康检查、最小 API 等）没有控制器元数据，交由 Furion 默认策略处理
                return;
            }

            var controllerName = descriptor.ControllerName ?? string.Empty;
            var actionName = descriptor.ActionName ?? string.Empty;

            // 操作日志过滤器要按「本次请求命中的按钮」判断是否记录日志（菜单管理里的按钮开关），
            // 这里先把解析出的权限码挂到 Items 上；超管/跳过校验的接口也要挂，否则超管关掉开关仍会记录。
            var requiredCodes = ResolvePermissionCodes(controllerName, actionName);
            httpContext.Items[BaseCore.Core.Filter.OperationLog.OperationLogFilter.PermissionCodesItemKey] = requiredCodes;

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
                // 超管平时直通；「按钮是否可见」的关闭由 ButtonVisibilityFilter 在动作过滤器里兜（那里可以查库，
                // 本方法所在的鉴权链路必须保持缓存只读，见 ArchitectureTests.Auth_pipeline_is_cache_only）。
                return;
            }

            if (IsPermissionCheckSkipped(controllerName))
            {
                return;
            }

            if (requiredCodes.Count == 0)
            {
                // 无法按约定映射到权限码的动作（自定义动作名）不做拦截；
                // Shadow 模式只记录一次，用于切 Strict 前把漏登记的动作补进 CustomActionPermissions。
                if (BaseCoreRuntime.IsPermissionShadow && !IsPermissionExempt(controllerName, actionName))
                {
                    ReportUnregisteredPermissionAction(controllerName, actionName);
                }

                return;
            }

            if (cacheData.PermissionCodes is not null
                && requiredCodes.Any(code => cacheData.PermissionCodes.Any(x => string.Equals(x, code, StringComparison.OrdinalIgnoreCase))))
            {
                return;
            }

            LogSaveHelper.LogSysData(
                $"接口权限校验未通过-用户{HttpContextHelper.UserId}-租户{HttpContextHelper.TenantId}",
                $"JwtHandler.AuthorizeEndpoint{Environment.NewLine}权限码-{string.Join("|", requiredCodes)}{Environment.NewLine}路径-{httpContext.Request.Path}{Environment.NewLine}已授权-{string.Join(",", cacheData.PermissionCodes ?? new List<string>())}");

            throw new AppFriendlyException($"未授权访问接口 {requiredCodes[0]}，请联系管理员授权", StatusCodes.Status403Forbidden);
        }

        /// <summary>
        /// 自定义动作名（上传/导出/审核/生成/改品牌…）→ 权限码。
        /// </summary>
        /// <remarks>
        /// <see cref="BuildPermissionCode"/> 只认 list/add/upd/del 这几类约定动词，
        /// 诸如 <c>File.Upload</c>、<c>UiDataTransfer.Import</c>、<c>SysNumberRule.Generate</c>
        /// 这种带业务语义的动作名原本返回 null，等于「接口没有权限校验」——
        /// 界面上虽然按权限码隐藏了按钮，但直接调接口仍然能改数据。这里把语义动作显式登记成码。
        /// 值支持多个码（满足任意一个即放行），用于“一个接口服务多个按钮”的场景。
        /// </remarks>
        private static readonly Dictionary<string, string[]> CustomActionPermissions = new(StringComparer.OrdinalIgnoreCase)
        {
            // 文件：租户页（/sys/file）与平台页（/plat/file）复用同一个 File 控制器，
            // 菜单按钮编号都按「控制器名:动作」的规范口径（file:*），不再有 plat_file 别名。
            ["File.Upload"] = ["file:upload"],
            ["File.Download"] = ["file:download"],
            ["File.List"] = ["file:list"],
            ["File.Get"] = ["file:list"],
            ["File.Del"] = ["file:del"],
            // 报表/看板背景图：设计器与报表工作台都要传，按报表的「修改」权限放行（不额外开 file:upload，
            // 否则每一份报表角色都得再勾一个文件按钮）。删旧图同理——两者都只动 bizType=report-bg 的文件。
            ["File.UploadReportBackground"] = ["sys_report:upd"],
            ["File.DelReportBackground"] = ["sys_report:upd"],
            ["SysUser.ChangePassword"] = ["sys_user:upd"],
            // 读「某账号已分配的角色」是编辑表单 / 角色弹窗的辅助读取，按 list 校验，
            // 否则有修改权但没有“分配角色”权的管理员会打不开用户编辑表单。
            ["SysUser.GetRoles"] = ["sys_user:list"],
            // 平台「管理员管理」页的控制器是 PlatUser，权限码因此是 plat_user:*
            ["PlatUser.GetRoles"] = ["plat_user:list"],
            ["SysRolePermission.SaveAuthorizeMenus"] = ["sys_role:upd"],
            ["PlatRolePermission.SaveAuthorizeMenus"] = ["plat_role:upd"],
            ["UiDataTransfer.Template"] = ["sys_import_config:template"],
            ["UiDataTransfer.Export"] = ["sys_import_config:export"],
            ["UiDataTransfer.Import"] = ["sys_import_config:import"],
            ["SysNumberRule.Preview"] = ["sys_number_rule:preview"],
            ["SysNumberRule.Generate"] = ["sys_number_rule:generate"],
            // 平台「流水号规则」页是独立控制器（PlatNumberRule），权限码 plat_number_rule:*，
            // 与租户/模板租户那套 sys_number_rule:* 分开授权：同一个动作在两套页面上是两条登记。
            ["PlatNumberRule.Preview"] = ["plat_number_rule:preview"],
            ["PlatNumberRule.Generate"] = ["plat_number_rule:generate"],
            // 流水号规则启停：与接口令牌同一口径，复用「修改」的权限码——能改规则的人就能启停，
            // 不额外造 setstatus 按钮（停用只是不再取号，配置与历史号码都保留）。
            ["SysNumberRule.SetStatus"] = ["sys_number_rule:upd"],
            ["PlatNumberRule.SetStatus"] = ["plat_number_rule:upd"],
            // 接口令牌：启用/停用是给运维的应急处置，和「修改」同一个权限码；
            // 「生成编码」只是给弹窗填个建议值，按「申请」的权限码校验。
            ["SysApiToken.SetStatus"] = ["sys_api_token:upd"],
            ["SysApiToken.SuggestCode"] = ["sys_api_token:add"],
            // 定时任务：启停（SetStatus）按惯例会映射到 sys_job:upd，但界面把「启用/停用」当成独立按钮，
            // 所以两种权限码都认——只授 setstatus 也能启停，沿用「修改」权限的老角色同样可用。
            ["SysJob.SetStatus"] = ["sys_job:setstatus", "sys_job:upd"],
            // 菜单启停：与定时任务同一口径，独立按钮独立权限码（没有 setstatus 授权的人看不到按钮）
            ["SysMenu.SetStatus"] = ["sys_menu:setstatus"],
            ["PlatMenu.SetStatus"] = ["plat_menu:setstatus"],
            ["SysJob.Trigger"] = ["sys_job:upd", "sys_job:add"],
            // 调度对接（UiJobReport）：调度服务用 job:* 令牌调用时根本不会走到权限码校验，
            // 这两条是给「人工用登录态调试」兜底的——没有任务权限的人不该能拉任务清单/伪造执行结果。
            ["UiJobReport.Jobs"] = ["sys_job:list"],
            ["UiJobReport.Report"] = ["sys_job:upd"],
            // 平台配置页：界面品牌 / 登录验证码 / 单点登录 三处写操作
            ["UiBranding.Save"] = ["plat_config:brand"],
            // Logo 上传：平台配置页与租户配置页共用同一个接口（scope 由请求体区分，服务端再校验平台身份）
            ["UiBranding.UploadLogo"] = ["plat_config:brand"],
            ["UiBranding.UploadTenantLogo"] = ["sys_tenant_config:upd"],
            ["UiBranding.ResetLogo"] = ["plat_config:brand"],
            ["UiBranding.ResetTenantLogo"] = ["sys_tenant_config:upd"],
            // 租户配置页（租户管理员改本租户品牌）
            ["UiBranding.SaveTenant"] = ["sys_tenant_config:upd"],
            ["UiLoginSetting.Save"] = ["plat_config:login_captcha", "sys_tenant_config:upd"],
            ["UiTenantSetting.Save"] = ["plat_config:single_login", "sys_tenant_config:upd"],
            // 打印预览开关：租户配置页与平台基础数据（模板租户 BASEDATA）共用同一张「功能开关」卡。
            ["UiPrintSetting.Save"] = ["sys_tenant_config:upd", "sys_config:upd"],
            // 定时任务运行时动作：立即执行沿用「改任务」的码，启停沿用 SetStatus 的码（与 SysJobController 一致）。
            ["UiJobRuntime.Run"] = ["sys_job:upd"],
            ["UiJobRuntime.Toggle"] = ["sys_job:setstatus"],
            // 设备单点登录（一台设备只允许登录一个账户）只有平台一个作用域，所以只认平台配置的权限码
            ["UiDeviceSingleLogin.Save"] = ["plat_config:device_single_login", "sys_config:upd"],
            // 登录页身份切换按钮开关（sys.loginSwitch @ PLATFORM）：与登录验证码同属「登录页自身展示」，
            // 复用已有的 plat_config:login_captcha 按钮，不新增菜单种子（也就不会动自检的按钮计数）。
            ["UiLoginSwitch.Save"] = ["plat_config:login_captcha"],
            // 默认密码 / JWT 超时：同一张卡片会出现在「系统配置」（sys_config:upd）、
            // 「平台基础数据」（模板租户的系统配置，也是 sys_config:upd）和「平台配置」（plat_config:brand）
            ["UiSecuritySetting.Save"] = ["sys_config:upd", "plat_config:brand"],
            // 日志保留天数：与安全设置同一张卡片的两处落点（租户配置 / 平台配置），权限码口径保持一致
            ["UiLogRetention.Save"] = ["sys_config:upd", "plat_config:brand"],
            // 状态流转一个接口服务五个按钮（审核通过 / 驳回 / 禁用 / 启用 / 改有效期）：
            // 接口层只校验“至少拥有其中一个状态权限”，按钮级细分由界面按动作码控制。
            ["PlatTenant.SetStatus"] = ["plat_tenant:audit", "plat_tenant:reject", "plat_tenant:disable", "plat_tenant:enable", "plat_tenant:expire"],
            ["PlatTenant.InitBaseData"] = ["plat_tenant:upd"],
            // 租户改名：与列表上「修改」按钮同一个权限码
            ["PlatTenant.Rename"] = ["plat_tenant:upd"],
            // 在线用户：平台页与租户页共用一个接口，菜单按钮编号统一按控制器名（ui_online_user:list / :kick），
            // 平台/租户只是各自挂一颗页签，权限码不再分叉。
            ["UiOnlineUser.List"] = ["ui_online_user:list"],
            ["UiOnlineUser.Offline"] = ["ui_online_user:kick"],
            // 垃圾站（软删除恢复）：Status / Restore / Purge / SetEnabled 都不在动词表里，
            // 不在这里登记就等于「接口完全不校验」——任何登录用户直接 POST 就能物理删数据、改开关。
            // 2026-11 起这几个码都有菜单承载（「系统配置」页签下的隐藏按钮 ui_recycle_*），角色可以授权。
            //
            // Status 只是装饰性的「开关开着没」：垃圾站入口本身按 ui_recycle:list 显隐
            // （EntityCrud 的 _canRecycle / TreeDetailPanel 同一口径），能看见入口的人必须能读到开关，
            // 否则表现就是「页面一打开就弹 403 未授权访问接口 ui_recycle:status」（TEST 账号实测）。
            // 所以 Status 接受 list / setenabled / status 任一命中，别把网格页和配置页逼成同一个精确授权。
            ["UiRecycle.Status"] = ["ui_recycle:list", "ui_recycle:setenabled", "ui_recycle:status"],
            ["UiRecycle.List"] = ["ui_recycle:list"],
            ["UiRecycle.Restore"] = ["ui_recycle:restore"],
            ["UiRecycle.Purge"] = ["ui_recycle:purge"],
            ["UiRecycle.SetEnabled"] = ["ui_recycle:setenabled"],
            // 导出只读、但走的是 POST（文件流），也不在动词约定里，同样显式登记
            ["UiRecycle.Export"] = ["ui_recycle:export"],
            // 读取类动作没有约定动词前缀（Load/Tree/MyMenus/Regenerate/Files...），
            // 在 Lenient 下它们「不校验」，切 Strict 后会回落成「控制器:动作蛇形」并被拦死，
            // 非超管打开页面就 403。这里按动作对应的页面补上 list/upd 码。
            ["UiDataTransfer.Configs"] = ["sys_import_config:list"],
            // 消息模板页的「归属租户」下拉：只读，跟随模板列表的查看权限
            ["UiMessageTemplate.Tenants"] = ["ui_message_template:list"],
            // 平台「定时任务 / 任务执行日志」的「归属」下拉：只读，跟随各自列表的查看权限
            ["PlatJob.Tenants"] = ["plat_job:list"],
            ["PlatJobLog.Tenants"] = ["plat_job_log:list"],
            ["UiSecuritySetting.Load"] = ["sys_config:list", "plat_config:brand"],
            ["UiLogRetention.Load"] = ["sys_config:list", "plat_config:brand"],
            ["UiDeviceSingleLogin.Load"] = ["sys_config:list", "plat_config:brand"],
            ["PlatApiToken.Regenerate"] = ["plat_api_token:regenerate"],
            ["PlatApiToken.Apis"] = ["plat_api_token:list"],
            ["PlatApiToken.SuggestCode"] = ["plat_api_token:add"],
            ["SysApiToken.Regenerate"] = ["sys_api_token:regenerate"],
            ["SysApiToken.Apis"] = ["sys_api_token:list"],
            ["SysApiToken.SuggestCode"] = ["sys_api_token:add"],
            // 令牌界面的「运行账号」下拉与绑定：候选清单三个按钮（申请 / 修改 / 查看）都可能用到，
            // 绑定本身是一次「修改」——改的是令牌调用时的执行身份，与改授权范围同级。
            ["SysApiToken.Users"] = ["sys_api_token:add", "sys_api_token:upd", "sys_api_token:list"],
            ["SysApiToken.SetRunUser"] = ["sys_api_token:upd"],
            ["PlatApiToken.Users"] = ["plat_api_token:add", "plat_api_token:upd", "plat_api_token:list"],
            ["PlatApiToken.SetRunUser"] = ["plat_api_token:upd"],
            ["PlatMenu.Tree"] = ["plat_menu:list"],
            ["SysMenu.JsonToObj"] = ["sys_menu:list"],
            ["PlatRolePermission.AuthorizeMenus"] = ["plat_role:list"],
            ["SysRolePermission.AuthorizeMenus"] = ["sys_role:list"],
            ["PlatTenant.Audit"] = ["plat_tenant:audit"],
            ["PlatUser.AssignRoles"] = ["plat_user:upd"],
            // 数据库连接：同一个控制器既服务租户页（/sys/db-connection）又服务平台页（/plat/basedata/db-connection），
            // 菜单按钮编号统一成控制器口径 sys_db_connection:*（原来的 plat_db_connection:* 别名已废止）。
            // 「测试连接」是平台页独有的按钮（sys_db_connection:test）；租户页没有这颗按钮，仍按修改权限校验。
            ["SysDbConnection.List"] = ["sys_db_connection:list"],
            ["SysDbConnection.Get"] = ["sys_db_connection:list"],
            ["SysDbConnection.Add"] = ["sys_db_connection:add"],
            ["SysDbConnection.Upd"] = ["sys_db_connection:upd"],
            ["SysDbConnection.Upds"] = ["sys_db_connection:upd"],
            ["SysDbConnection.Dels"] = ["sys_db_connection:del"],
            ["SysDbConnection.Test"] = ["sys_db_connection:test", "sys_db_connection:upd"],
            ["SysUser.Names"] = ["sys_user:list"],
            ["File.Stream"] = ["file:download"],
            // 打印服务：模板 CRUD 的动词推导出来就是 sys_print_template:*，与菜单按钮一致，不需要登记；
            // 这里只登记不在动词表里的动作（ByCode / Copy）。PrintHost 用 print:* 接口令牌调用时
            // 根本不走权限码校验，这几条是给「登录态人工调试」兜底。
            ["SysPrintTemplate.ByCode"] = ["sys_print_template:list"],
            // 复制本质上是一次「新增」：按新增权限码校验，只读用户不能复制出可写模板
            ["SysPrintTemplate.Copy"] = ["sys_print_template:add"],
            // 打印任务：外部系统调 Invoke 入队、打印终端 Claim/Complete，都属于「发起/处理打印」，
            // 按控制器口径挂在 print_job:add 上；列表按 print_job:list。
            // 备选码 sys_print_template:list：打印工作台（/print、/design）本身就是「打印模板」菜单打开的，
            // 能看模板列表的人就该能打——而 print_job:* / print_barcode:* / print_log:add 这些动作
            // 没有任何菜单按钮承载，管理员压根没地方授权，普通角色（如访客）会全部 403。
            ["PrintJob.Invoke"] = ["print_job:add", "sys_print_template:list"],
            ["PrintJob.InvokeBatch"] = ["print_job:add", "sys_print_template:list"],
            ["PrintJob.List"] = ["print_job:list", "sys_print_template:list"],
            ["PrintJob.Pending"] = ["print_job:add", "sys_print_template:list"],
            ["PrintJob.Claim"] = ["print_job:add", "sys_print_template:list"],
            ["PrintJob.Complete"] = ["print_job:add", "sys_print_template:list"],
            ["PrintJob.Cancel"] = ["print_job:add", "sys_print_template:list"],
            // 打印日志：List 的动词推导就是 print_log:list，不需要登记；
            // Write 是打印服务页面（浏览器里点了打印/预览）回填动作日志用，按「新增」口径。
            ["PrintLog.Write"] = ["print_log:add", "sys_print_template:list"],
            // 操作日志 / 平台操作日志 / 平台令牌日志：菜单按钮编号与控制器推导码已经统一
            // （sys_operation_log / plat_operation_log / plat_api_access_log），
            // 动词推导即可命中，这里不再需要短编码映射（老库的短编码由 DBInit 的迁移改名）。
            // 条码渲染：设计器/预览时由 &lt;img src&gt; 直接取图，属于只读能力，按控制器口径走 list。
            // 备选码 sys_print_template:list 同上面「能看模板的人就能打」：print_barcode:list 没有菜单按钮承载，
            // 不挂备选码时非超管打开 `/design` 或 `/print` 的二维码/条码就是一张破图（接口 403）。
            ["PrintBarcode.Svg"] = ["print_barcode:list", "sys_print_template:list"],
            ["PrintBarcode.Render"] = ["print_barcode:list", "sys_print_template:list"],
            // CPCL 指令测试：把浏览器生成的指令留档到文件管理，能看模板列表的人即可自测
            ["UiPrintCpcl.Test"] = ["sys_print_template:list"],
            // 消息中心（模板/订阅/渠道/日志/站内信/外部发信）的语义动作不写在这里：
            // 它们由 BaseCore.Messaging 自己的 MessageCenterServiceCollectionExtensions.RegisterPermissionCodes()
            // 登记到 PermissionMapRegistry（模块自治，Core 不需要知道业务模块的动作名）。
            // 同理，凡是「页面上有按钮」的动作都靠动词推导或菜单按钮承载，不再集中堆在这张表里。
        };

        /// <summary>
        /// 显式免权限码的控制器（整类）：自服务偏好与字典
        /// </summary>
        /// <remarks>
        /// <c>UiGrid</c>（网格列宽/偏好）、<c>UiQueryPref</c>（查询偏好）、<c>UiDict</c>（字典下拉）
        /// 是每个登录用户都要用的自服务接口，没有对应的管理菜单可授权；Strict 模式下必须有明确出口，
        /// 否则普通角色连表格都渲染不出来。**仍然要求登录**（<see cref="JwtHandler"/> 只放行权限码校验）。
        /// <para>
        /// <c>UiProfile</c>（顶栏「个人信息」：读自己的资料 / 保存昵称邮箱手机号头像 / 自助改密）同理——
        /// 每个登录账号都要能改自己的资料，而请求体里没有“改谁”，服务只用令牌里的用户 ID 定位行。
        /// </para>
        /// </remarks>
        private static readonly HashSet<string> SelfServiceControllers = new(StringComparer.OrdinalIgnoreCase)
        {
            "UiGrid", "UiQueryPref", "UiDict", "UiProfile",
            // 个人设置（主题/密度/默认首页/提醒/自动锁屏）：只读写当前登录用户自己那一行，
            // 每个能登录的人都该能调，没有对应的管理菜单可授权。
            "SysUserSetting",
            // 个人头像上传：文件以 BizType=avatar 落库并写回当前用户那一行，
            // 普通账号没有 file:upload 权限也得能换自己的头像，所以整类免校验。
            "UiAvatar",
        };

        /// <summary>
        /// 显式免权限码的动作（单点）：登录页/后台外壳读取的展示配置、外部应用票据签发
        /// </summary>
        private static readonly HashSet<string> SelfServiceActions = new(StringComparer.OrdinalIgnoreCase)
        {
            "UiBranding.Load", "UiBranding.LoadTenant",
            "UiLoginSetting.Load",
            // 登录页身份切换开关：平台配置页首屏就问一次（只读一个布尔，不涉及任何租户数据）
            "UiLoginSwitch.Load",
            "UiTenantSetting.Load", "UiTenantSetting.IsSingleLoginEnabledAsync",
            // 消息中心顶栏通知栏与「我的消息」：每个登录用户都要拉自己的未读数、点开时标已读，
            // 这些接口只操作当前登录用户自己的数据（服务内部按 HttpContextHelper.UserId 过滤），
            // 没有对应的管理菜单可授权；管理面（模板/订阅/渠道/日志）仍走 UiMessage* 的权限码。
            "UiMessage.List", "UiMessage.UnreadCount", "UiMessage.MarkRead", "UiMessage.MarkAllRead", "UiMessage.Dels",
            // 打印服务页面（BaseCore.PrintHost）读「打印预览」开关：能打开打印页的登录用户都要读，
            // 这些账号通常没有 sys_tenant_config:upd；Save 仍在 CustomActionPermissions 里按权限码校验。
            "UiPrintSetting.Load",
            "Ui.SessionAlive",
            // 导航菜单是「我的菜单」：后台外壳（含登录时拉一次导航树）每个登录用户都要读，
            // 内容本来就只含本人被授权的菜单。挂到 plat_menu:list / sys_menu:list 上会让
            // 「没有菜单管理权限」的普通账号连后台都进不去（403 → 外壳误判会话失效，一直弹重新登录）。
            "PlatMenu.MyMenus", "SysMenu.MyMenus",
            // 「编号规则」候选：后台所有网格的「列设置 → 编号规则」下拉都要读它（只用来选一个编码），
            // 属于界面公用查询，没有对应的管理菜单可单独授权。管理页（SysNumberRule）的
            // add/upd/del 以及 Preview/Generate 仍然各要各的权限码。
            "SysNumberRule.List",
            // AI 智能宠物：每个登录用户都要看「开没开」并跟它对话，宠物只操作当前浏览器页面
            // 与自己的会话（服务端无历史、无落库），没有对应的管理菜单可授权；
            // 平台配置里的 AI 设置（LoadSettings/SaveSettings/Test）仍要 plat_config:ai。
            "UiAi.Status", "UiAi.Ask",
            // 语音输入：平台与租户都要用（识别走本地模型，不涉及平台配置读写），与对话入口同口径免校验
            "UiAiVoice.Status", "UiAiVoice.Transcribe",
        };

        /// <summary>
        /// 该动作是否显式免权限码校验（供 <c>BaseCore.SelfTest</c> 的覆盖率用例复用同一口径）
        /// </summary>
        internal static bool IsPermissionExempt(string controllerName, string actionName)
            => SelfServiceControllers.Contains(controllerName)
               || SelfServiceActions.Contains($"{controllerName}.{actionName}");

        /// <summary>
        /// 控制器改名（S3-4 拼写修正）后的旧权限码别名：新控制器名 → 旧控制器名
        /// </summary>
        /// <remarks>
        /// <c>SysPermisionController → SysPermissionController</c>、<c>SysQueryControllor → SysQueryController</c>
        /// 是拼写修正，但权限码由类名推导，改名后存量角色手里的旧码（<c>sys_permision:list</c>）会失效。
        /// 推导时同时接受新旧两种码，过渡两个版本；新库的菜单授权直接用新码。
        /// </remarks>
        private static readonly Dictionary<string, string> LegacyControllerAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["SysPermission"] = "SysPermision",
            ["SysQuery"] = "SysQueryControllor",
        };

        /// <summary>
        /// 解析一个动作需要的权限码集合（空集合表示不校验）。
        /// </summary>
        private static List<string> ResolvePermissionCodes(string controllerName, string actionName)
        {
            if (string.IsNullOrWhiteSpace(controllerName) || string.IsNullOrWhiteSpace(actionName))
            {
                return new List<string>();
            }

            // 0) 显式免校验（自服务偏好、字典下拉、外壳/登录页展示配置）
            if (IsPermissionExempt(controllerName, actionName))
            {
                return new List<string>();
            }

            // 1) 运行期注册表（模块自注册，后注册覆盖内置）
            if (PermissionMapRegistry.TryGet($"{controllerName}.{actionName}", out var registeredCodes))
            {
                return registeredCodes.ToList();
            }

            // 2) 底座内置的语义动作映射
            if (CustomActionPermissions.TryGetValue($"{controllerName}.{actionName}", out var customCodes) && customCodes.Length > 0)
            {
                return customCodes.ToList();
            }

            // 3) 按动词前缀推导
            var permissionCode = BuildPermissionCode(controllerName, actionName);
            if (string.IsNullOrWhiteSpace(permissionCode))
            {
                return new List<string>();
            }

            var codes = new List<string> { permissionCode };

            // 3.1) 类名拼写修正的过渡期：同一个动作同时接受旧控制器名推导出的权限码
            if (LegacyControllerAliases.TryGetValue(controllerName, out var legacyControllerName))
            {
                var legacyPrefix = ToSnakeCase(legacyControllerName) + ":";
                var actionPart = permissionCode[(permissionCode.IndexOf(':') + 1)..];
                codes.Add(legacyPrefix + actionPart);
            }

            return codes;
        }

        /// <summary>
        /// Shadow 模式下已报告过的动作（每个进程每个动作只记一次，避免每次请求刷日志）
        /// </summary>
        private static readonly ConcurrentDictionary<string, byte> ShadowReportedActions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Shadow 模式：记录一次「动作没有可用的权限码」，用于切 Strict 前补登记
        /// </summary>
        private static void ReportUnregisteredPermissionAction(string controllerName, string actionName)
        {
            var key = $"{controllerName}.{actionName}";
            if (!ShadowReportedActions.TryAdd(key, 0))
            {
                return;
            }

            var message = $"权限码未登记（Shadow）：{key} 无法按动词约定推导出权限码，当前放行。" +
                          "切 Strict 前请登记到 JwtHandler.CustomActionPermissions 或 PermissionMapRegistry。";
            Console.Error.WriteLine($"[BaseCore] {message}");

            try
            {
                LogSaveHelper.LogSysData($"权限码未登记-Shadow-{key}", message);
            }
            catch
            {
                // Shadow 只做收集，日志管道异常不能影响请求
            }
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
        /// 动作名前缀 → 权限码动作类别：映射表与推导规则收口在 <see cref="PermissionCodeRules"/>，
        /// 与「接口令牌授权范围」清单共用一份，避免界面显示的码和这里校验的码不一致。
        /// </summary>
        private static (string Prefix, string Verb)[] ActionVerbPrefixes => PermissionCodeRules.ActionVerbPrefixes;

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

            var byVerb = PermissionCodeRules.TryBuildByVerb(controllerName, actionName);
            if (!string.IsNullOrWhiteSpace(byVerb))
            {
                return byVerb;
            }

            // 推导不出来：
            //   Lenient（默认）= 历史行为，不校验（宁可少拦，避免升级后存量按钮集体 403）；
            //   Strict        = 返回稳定编码「控制器:动作蛇形」，界面上可以按它授权（fail-closed）。
            return BaseCoreRuntime.IsPermissionStrict ? PermissionCodeRules.BuildStrict(controllerName, actionName) : null;
        }

        /// <summary>
        /// 大驼峰/帕斯卡命名转蛇形：SysUser → sys_user，SysUserPermission → sys_user_permission
        /// </summary>
        private static string ToSnakeCase(string name) => PermissionCodeRules.ToSnakeCase(name);

        /// <summary>
        /// 供「接口令牌授权范围」清单显示：这个控制器动作在鉴权时会校验哪些权限码（第一个为主码）。
        /// </summary>
        /// <remarks>
        /// 走的是与鉴权完全相同的解析顺序（免校验 → 运行期注册表 → 内置语义映射 → 动词推导），
        /// 所以清单里显示的权限码就是真正会拦人的那个；取不到（免校验/Shadow 下无法推导）时回落 Strict 码。
        /// </remarks>
        public static IReadOnlyList<string> ResolvePermissionCodesFor(string controllerName, string actionName)
        {
            var codes = ResolvePermissionCodes(controllerName, actionName);
            if (codes.Count > 0)
            {
                return codes;
            }

            return IsPermissionExempt(controllerName, actionName)
                ? Array.Empty<string>()
                : new[] { PermissionCodeRules.BuildStrict(controllerName, actionName) };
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
                LogSaveHelper.LogSaveError(ex, $"[降级] JwtHandler.onRefreshing启动异步任务失败");
            }

        };

    }
}