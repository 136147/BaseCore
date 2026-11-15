
using BaseCore.Redis;
using Furion.DataEncryption;
using Furion.DataValidation;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using LogHelper;
using Mapster;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using SqlSugar.Extensions;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 授权服务
    /// </summary>
    public class AuthService(UserContextService UserContextService,
        ISysUserService SysUserService,
        ISysOnlineService SysOnlineService,
        ISysTenantService SysTenantService,
        ISysRolePermissionService SysRolePermissionService,
        ISysMenuService SysMenuService,
        LoginCacheService LoginCacheService,
        ISysTenantUserService SysTenantUserService,
        ISysRoleUserService SysRoleUserService,
        IDistributedCache DistributedCache) : IAuthService, ITransient
    {
        #region 登录配置相关

        /// <summary>
        /// 登录
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<LoginOutDto> Login(LoginDto data)
        {           
            // 用户ID+设备类型+IP作为登录缓存的唯一，增加配置是否允许挤掉登录用户
            var result = new LoginOutDto();

            // 检查时间校验

            string token = string.Empty;
            string refreshToken = string.Empty;
            var ip = HttpContextHelper.RequestIpv4;

            // 校验账户密码和获取用户信息
            var user = await CheckAndRetUser(data);
            var userId = user.Id;

            // 服务账号（接口令牌/定时任务的机器身份）不允许登录界面
            if (user.UserType == SysUserTypeEnum.Service)
            {
                throw Oops.Oh($"账户 {user.UserName} 是服务账号，只能通过接口令牌调用，不能登录后台！");
            }

            // 平台管理员不允许通过租户登录入口登录
            if (user.UserType != SysUserTypeEnum.TenantUser)
            {
                throw Oops.Oh($"账户 {user.UserName} 是平台管理员，请通过平台管理后台登录！");
            }

            // 获取租户信息
            var tenant = await SysTenantService.GetByTenantId(data.TenantId);
            if (tenant == null)
            {
                // 业务异常：HTTP 200 + bizCode，前端可按码分支，提示语保持原样（避免暴露租户是否存在）
                throw new BusinessException("AUTH_TENANT_NOT_FOUND", "无效登录信息！");
            }

            // 设备类型归一化：保证登录缓存 Key、在线表、Token claim 使用同一个合法值
            var deviceType = LoginSessionHelper.NormalizeDeviceType(data.DeviceType);

            // 设置用户缓存
            UserContextService.InitData(userId, data.TenantId, deviceType);

            if (!await SysTenantUserService.CheckUserHasPermision())
            {
                throw Oops.Oh($"账户 {user.UserName} 无权限访问租户 {tenant.Name}！");
            }

            // 不再按「同一个 IP 只留一个用户」清在线行：那会把同一台电脑/同一出口 IP 上
            // 其它账户的在线行直接置离线（多账号同时在线时在线用户页只剩一条）。
            //
            // 也不再尝试「同 IP 复用旧会话」：登录请求是匿名的，没有令牌里的会话标识（SessionId），
            // 而登录缓存是按「租户:用户:设备类型:会话」分槽存放的，匿名请求根本定位不到某个具体会话。
            // 以前那段复用判断要么恒不命中，要么在按住户过滤不严时把别的会话置离线，
            // 现在统一改成「每次登录签发新会话」：单点登录 / 设备单点登录开关负责收尾。

            // 获取顶层组织信息(不做)

            // 角色
            var roleInfo = await SysRoleUserService.GetRoleIdsByUserId(user.Id);
            var roleIds = roleInfo.Ids;
            var roleIdsStr = string.Join(TokenEnum.SplitStr, roleIds);

            // 权限信息
            var permissions = await SysRolePermissionService.GetListByRoleIds(roleIds) ?? new List<SysRolePermissionOutDto>();
            var permissionIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.Id));

            // 授权菜单
            var menuIdList = permissions.Select(x => x.MenuId).Distinct().ToList();
            var menuIds = string.Join(TokenEnum.SplitStr, menuIdList);

            // 权限码：统一按“按钮类型菜单”反查（{controller}:{action} 约定挂在按钮菜单 PermissionCode 上），
            // 不再依赖角色权限行的导航计算属性，避免导航未加载时权限码全空、接口级授权恒 403。
            var permissionCodes = await SysMenuService.GetPermissionCodesByIds(menuIdList);

            // 被「是否可见」关掉的按钮：界面黑名单（超管的按钮显隐不看权限码）+ 服务端拒绝（JwtHandler）。
            var hiddenPermissionCodes = await SysMenuService.GetHiddenPermissionCodesAsync();

            // 本次登录的会话标识：登录缓存按「租户:用户:设备类型:会话」存放。
            // 「单点登录」关闭时，同一账号在多台设备上各有一份缓存，新登录不会覆盖旧会话的槽位，
            // 旧界面的令牌因此仍然有效；打开时在写缓存后作废该账号的其它会话。
            var loginSessionId = System.Guid.NewGuid().ToString("N");
            LoginCacheService.KeySegment = loginSessionId;

            // 构建Token
            if (string.IsNullOrWhiteSpace(token))
            {
                token = await BuildToken(user, roleIdsStr, permissionIds, menuIds, tenant, deviceType, loginSessionId);
            }
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                refreshToken = await BuildRefreshToken(token);
            }

            var expiredTime = ResolveJwtExpiredMinutes(tenant);
            var loginTime = SysRolePermissionService.Db.GetDate();

            // 组装返回数据
            result.User = user;
            result.Token = token;
            result.RefreshToken = refreshToken;
            result.Tenant = tenant;
            result.RoleIds = roleIds;
            result.PermissionIds = permissions.Select(x => x.Id).ToList();
            result.MenuIds = permissions.Select(x => x.MenuId).ToList();
            result.IP = ip ?? string.Empty;
            result.ExpiredTime = expiredTime;
            result.LoginTime = loginTime;
            result.PermissionCodes = permissionCodes;
            result.HiddenPermissionCodes = hiddenPermissionCodes;
            result.DeviceType = deviceType;
            result.IsSuperAdmin = roleInfo.IsSuperAdmin;
            
            // 写入在线表
            var onlineId = await SysOnlineService.AddRtIdAsync(new SysOnlineSaveDto
            {
                TenantId = tenant.TenantId,
                UserId = userId,
                DeviceType = deviceType,
                OnlineStatus = OnlineStatusEnum.Online,
                CreatedId = userId,
                Token = token,
                RefreshToken = refreshToken,
                ClientIp = ip,
                LoginTime = loginTime,
                LastActiveTime = loginTime,
                SessionId = loginSessionId,
                DeviceId = data.DeviceId,
                UiSessionId = data.UiSessionId,
                UserAgent = LoginSessionHelper.CurrentUserAgent(),
            });
            result.OnlineId = onlineId;

            // Token直接写入缓存，做登出的校验
            var redisCache = result.Adapt<LoginCacheDto>();

            await LoginCacheService.SetLoginCacheAsync(redisCache);

            // 单点登录：同一账号只保留最新会话，旧会话立即失效（平台/租户各自由自己的配置行控制）
            if (await SingleLoginSwitch.IsEnabledAsync(SysRolePermissionService.Db, data.TenantId))
            {
                await LoginCacheService.RevokeUserSessionsAsync(data.TenantId, userId, deviceType, loginSessionId);
            }

            // 一台设备同时只允许登录一个账户：作废同一设备上其他账户的登录缓存与在线行（平台配置可关闭）
            if (await DeviceSingleLoginSwitch.IsEnabledAsync(SysRolePermissionService.Db))
            {
                await LoginSessionHelper.EnforceDeviceSingleAccountAsync(LoginCacheService, data.DeviceId, data.TenantId, userId, deviceType, onlineId);
            }

            // 返回的请求头加上Token和RefreshToken
            await LoginCacheService.SetHeaderToken(token, refreshToken);

            return result;
        }

        /// <summary>
        /// 登出
        /// </summary>
        /// <returns></returns>
        public async Task<bool> Logout()
        {
            // 清登录缓存并同步在线表状态（与平台登录共用同一套逻辑）
            await LoginSessionHelper.LogoutAsync(LoginCacheService);

            return true;
        }

        /// <summary>
        /// 注册新用户
        /// </summary>
        public async Task<bool> Register(RegisterDto data)
        {
            var tenant = await SysTenantService.GetByTenantId(data.TenantId);
            if (tenant == null)
            {
                throw Oops.Oh($"租户 {data.TenantId} 不存在！");
            }

            await SysUserService.RegisterAsync(data);
            return true;
        }

        /// <summary>
        /// 验证当前Token有效性并返回用户信息
        /// </summary>
        public async Task<LoginOutDto> Validate(ValidateReqDto data)
        {
            // 优先从 Redis 缓存获取登录信息
            var cacheData = await LoginCacheService.GetLoginCacheAsyncByUserInfo<LoginCacheDto>(data.TenantId, data.UserId, data.DeviceType);
            if (cacheData != null)
            {
                var result = cacheData.Adapt<LoginOutDto>();

                if (result != null)
                {
                    // 校验下IP是否一致
                    var ip = HttpContextHelper.RequestIpv4;
                    if (ip != null)
                    {
                        if (!result.IP.Equals(ip))
                        {
                            throw Oops.Oh("当前在线用户不是本设备登录，请重新登录！");
                        }
                    }
                }
                return result;
            }

            // 缓存不存在，直接报错
            throw Oops.Oh("登录信息无效，请重新登录！");

        }

        /// <summary>
        /// 检查和返回用户信息
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        private async Task<SysUserOutDto> CheckAndRetUser(LoginDto data)
        {
            var res = await SysUserService.CheckByLogin(data);
            if (!res.IsOk)
            {
                // 账号不存在 / 密码错误 / 验证码错误等统一走「登录失败」业务码；
                // 具体原因仍放在 message 里，前端按 bizCode=AUTH_LOGIN_FAILED 统一处理即可。
                throw new BusinessException("AUTH_LOGIN_FAILED", res.ErrMsg);
            }

            // 获取用户信息
            var user = res.User.EnsureNotNull();

            switch (user.Status)
            {
                case SysUserEnum.WaitAudit:
                    throw new BusinessException("AUTH_USER_PENDING", $"账户 {user.UserName} 正在审核中，请耐心等待！");
                case SysUserEnum.Normal:
                    break;
                case SysUserEnum.Disabled:
                    throw new BusinessException("AUTH_USER_DISABLED", $"账户 {user.UserName} 已被禁用，请联系管理员！");
                case SysUserEnum.Locked:
                    throw new BusinessException("AUTH_USER_LOCKED", $"账户 {user.UserName} 已被锁定，请联系管理员！");
                default:
                    break;
            }

            return user;
        }

        #endregion

        #region Token相关


        /// <summary>
        /// 构建token
        /// </summary>
        /// <param name="user"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public async Task<string> BuildToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, SysTenantOutDto tenant, DeviceTypeEnum deviceType, string? loginSessionId = null)
        {
            var result = string.Empty;

            result = JWTEncryption.Encrypt(BuildAccessToken(user, roleIds, permissionIds, menuIds, tenant , deviceType, loginSessionId), ResolveJwtExpiredMinutes(tenant));

            return result;
        }

        /// <summary>
        /// 签发令牌时使用的超时（分钟）。
        /// 优先级：系统配置 / 平台配置里的 sys.jwtExpiredMinutes（本租户 → 平台）→ jwt.json 的 JWTSettings:ExpiredTime。
        /// 配置成 0、负数、非数字都按“没配置”处理，回落到服务配置文件。
        /// </summary>
        private int ResolveJwtExpiredMinutes(SysTenantOutDto? tenant = null)
        {
            var tenantCode = tenant?.Code;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                tenantCode = HttpContextHelper.DataTenantId;
            }

            return RuntimeSettingHelper.ResolveJwtExpiredMinutes(SysRolePermissionService.Db, tenantCode);
        }

        private Dictionary<string, object> BuildAccessToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, SysTenantOutDto tenant, DeviceTypeEnum deviceType, string? loginSessionId = null)
        {
            var result = new Dictionary<string, object>();

            result.Add(ClaimTypes.NameIdentifier, user.Id);
            result.Add(ClaimTypes.Name, user.UserName ?? string.Empty);
            result.Add(TokenEnum.RoleIds, roleIds);
            result.Add(TokenEnum.PermissionIds, permissionIds);
            result.Add(TokenEnum.MenuIds, menuIds);
            result.Add(TokenEnum.TenantId, tenant.Code.ToStringN());
            result.Add(TokenEnum.DeviceType, deviceType);

            // 会话标识：登录缓存 Key 的最后一段，用于区分同一账号的多份登录会话
            if (!string.IsNullOrWhiteSpace(loginSessionId))
            {
                result.Add(TokenEnum.LoginSessionId, loginSessionId!);
            }

            return result;
        }

        public async Task<string> BuildRefreshToken(string accessToken)
        {
            var result = string.Empty;

            result = JWTEncryption.GenerateRefreshToken(accessToken, GetRefreshTokenDay());

            return result;
        }

        /// <summary>
        /// 获取 RefreshToken 有效期（单位：分钟，与 JWTEncryption.GenerateRefreshToken 的参数单位一致）
        /// </summary>
        private static int GetRefreshTokenDay()
        {
            return LoginSessionHelper.RefreshTokenMinutes();
        }

        /// <summary>
        /// 令牌续期（不要求访问令牌未过期，只要求它还能解析出身份 claim 且与刷新令牌配对）
        /// </summary>
        /// <remarks>
        /// 背景：Furion 的 <c>AutoRefreshToken</c> 只在“访问令牌已过期”时才工作，新令牌走响应头回传，
        /// 管理界面在服务端调用接口时很难稳定拿到，于是经常表现为“令牌过期后第一次请求被踢回登录页”。
        /// 这里给界面一个显式续期入口：在访问令牌还没过期时就换一对新令牌，界面的服务端会话直接保存，
        /// 就不会出现“过期瞬间的请求失败”。
        /// </remarks>
        public async Task<TokenRenewResult> Renew(TokenRenewDto data)
        {
            if (data is null || string.IsNullOrWhiteSpace(data.AccessToken) || string.IsNullOrWhiteSpace(data.RefreshToken))
            {
                throw Oops.Err(400, "续期需要同时提供访问令牌与刷新令牌");
            }

            var accessToken = data.AccessToken.Trim();
            var refreshToken = data.RefreshToken.Trim();

            var refreshJwt = JWTEncryption.ReadJwtToken(refreshToken);
            if (refreshJwt is null)
            {
                throw Oops.Err(401, "刷新令牌无效，请重新登录");
            }

            // 刷新令牌一次性使用，但“什么时候算重放”要区分开：
            // 界面会在访问令牌还没过期时主动续期（每轮都换一对新令牌），多个电路/多个并发请求
            // 手里可能还留着上一对令牌。如果只要出现在黑名单里就拒绝，就会把“另一个并发请求刚续过”
            // 当成攻击，界面拿不到新令牌，只能在旧令牌过期后一路 403「令牌无效」——
            // 用户看到的就是“登录后没多久就提示令牌失效”。
            // 所以黑名单只在“访问令牌已经过期”时才真正拒绝（那才是过期的旧刷新令牌被重放）。
            var blacklistCache = DistributedCache;

            // 刷新令牌与访问令牌必须配对：f=头、e=签名、s/l/k=载荷片段
            var paragraphs = accessToken.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (paragraphs.Length < 3)
            {
                throw Oops.Err(401, "访问令牌格式无效，请重新登录");
            }

            var matched = string.Equals(refreshJwt.GetPayloadValue<string>("f"), paragraphs[0], StringComparison.Ordinal)
                && string.Equals(refreshJwt.GetPayloadValue<string>("e"), paragraphs[2], StringComparison.Ordinal);
            if (matched)
            {
                var start = refreshJwt.GetPayloadValue<int>("s");
                var length = refreshJwt.GetPayloadValue<int>("l");
                matched = start >= 0 && length > 0 && start + length <= paragraphs[1].Length
                    && string.Equals(paragraphs[1].Substring(start, length), refreshJwt.GetPayloadValue<string>("k"), StringComparison.Ordinal);
            }

            if (!matched)
            {
                throw Oops.Err(401, "刷新令牌与访问令牌不匹配，请重新登录");
            }

            // 访问令牌即使已过期也能解析载荷（SecurityReadJwtToken 不做有效期校验）
            var accessJwt = JWTEncryption.SecurityReadJwtToken(accessToken);
            if (accessJwt is null)
            {
                throw Oops.Err(401, "访问令牌无法解析，请重新登录");
            }

            // 只有“访问令牌已过期 + 刷新令牌已登记黑名单”才判定为重放；
            // 访问令牌仍有效时允许再次续期（并发/多电路各自的副本），这是界面正常工作方式。
            var accessExpSeconds = accessJwt.Payload.Exp ?? 0L;
            var accessExpired = accessExpSeconds <= 0
                || DateTimeOffset.FromUnixTimeSeconds(accessExpSeconds) <= DateTimeOffset.UtcNow;
            if (accessExpired && !string.IsNullOrWhiteSpace(blacklistCache.GetString("BLACKLIST_REFRESH_TOKEN:" + refreshToken)))
            {
                throw Oops.Err(401, "刷新令牌已失效，请重新登录");
            }

            var payload = new Dictionary<string, object>();
            foreach (var item in accessJwt.Payload)
            {
                // 这三个由签名时重新生成，不能带过去
                if (item.Key is JwtRegisteredClaimNames.Iat or JwtRegisteredClaimNames.Nbf or JwtRegisteredClaimNames.Exp)
                {
                    continue;
                }

                payload[item.Key] = item.Value;
            }

            if (payload.Count == 0)
            {
                throw Oops.Err(401, "访问令牌缺少身份信息，请重新登录");
            }

            // 续期与登录用同一套超时：系统配置 / 平台配置优先，没配置才回落 jwt.json
            var renewTenantCode = payload.TryGetValue(TokenEnum.TenantId, out var renewTenantValue)
                ? renewTenantValue?.ToString()
                : null;
            var renewExpiredMinutes = RuntimeSettingHelper.ResolveJwtExpiredMinutes(SysRolePermissionService.Db, renewTenantCode);
            var newToken = JWTEncryption.Encrypt(payload, renewExpiredMinutes);
            var newRefreshToken = JWTEncryption.GenerateRefreshToken(newToken, LoginSessionHelper.RefreshTokenMinutes());

            // 把新令牌写回登录缓存（鉴权链路的权威来源）：缓存不存在说明会话已登出/被挤下线/超过有效期
            var tenantId = payload.TryGetValue(TokenEnum.TenantId, out var tenantValue) ? tenantValue?.ToString() ?? string.Empty : string.Empty;
            var userId = payload.TryGetValue(ClaimTypes.NameIdentifier, out var idValue) && idValue is not null
                ? Convert.ToDecimal(idValue, CultureInfo.InvariantCulture)
                : 0m;
            var deviceType = DeviceTypeEnum.Web;
            if (payload.TryGetValue(TokenEnum.DeviceType, out var deviceValue) && deviceValue is not null)
            {
                deviceType = LoginSessionHelper.NormalizeDeviceType((DeviceTypeEnum)Convert.ToInt32(deviceValue, CultureInfo.InvariantCulture));
            }

            // 会话标识：登录缓存 Key 的最后一段。单点登录关闭时同一账号有多份会话缓存，续期只能改自己那一份
            var renewSegment = payload.TryGetValue(TokenEnum.LoginSessionId, out var segmentValue)
                ? segmentValue?.ToString()
                : null;
            renewSegment = string.IsNullOrWhiteSpace(renewSegment) ? null : renewSegment!.Trim();

            var updated = await LoginCacheService.UpdateTokenByUserInfoAsync(tenantId, userId, deviceType, newToken, newRefreshToken, renewSegment);
            if (!updated)
            {
                // 会话可能建于升级前（缓存还挂在没有会话段的旧 Key 上），回退再试一次
                updated = renewSegment is null
                    ? false
                    : await LoginCacheService.UpdateTokenByUserInfoAsync(tenantId, userId, deviceType, newToken, newRefreshToken);
            }
            if (!updated)
            {
                throw Oops.Err(401, "登录状态已失效，请重新登录");
            }

            // 刷新令牌是一次性的：登记到和 Furion JWTEncryption.Exchange 完全相同的黑名单键，
            // 否则旧刷新令牌还能再续一次，等于永远续不完（安全上也不该允许）。
            try
            {
                var blacklistKey = "BLACKLIST_REFRESH_TOKEN:" + refreshToken;
                var cache = DistributedCache;
                var expireSeconds = refreshJwt.GetPayloadValue<long>(JwtRegisteredClaimNames.Exp);
                cache.SetString(blacklistKey, DateTimeOffset.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), new DistributedCacheEntryOptions
                {
                    AbsoluteExpiration = DateTimeOffset.FromUnixTimeSeconds(expireSeconds)
                });
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 续期登记旧刷新令牌黑名单");
            }

            return new TokenRenewResult
            {
                Token = newToken,
                RefreshToken = newRefreshToken,
                ExpiredTime = renewExpiredMinutes
            };
        }

        #endregion

    }

    public interface IAuthService 
    {
        /// <summary>
        /// 登录
        /// </summary>
        Task<LoginOutDto> Login(LoginDto data);
        /// <summary>
        /// 登出
        /// </summary>
        Task<bool> Logout();
        /// <summary>
        /// 注册新用户
        /// </summary>
        Task<bool> Register(RegisterDto data);
        /// <summary>
        /// 验证当前Token有效并返回用户信息
        /// </summary>
        Task<LoginOutDto> Validate(ValidateReqDto data);

        /// <summary>
        /// 令牌续期：用访问令牌 + 刷新令牌换一对新令牌（访问令牌可已过期）
        /// </summary>
        Task<TokenRenewResult> Renew(TokenRenewDto data);

    }

}
