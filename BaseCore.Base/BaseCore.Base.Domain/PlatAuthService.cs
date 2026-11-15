using BaseCore.Biz.Domain;
using Furion.DataEncryption;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using Mapster;
using Microsoft.AspNetCore.Http;
using SqlSugar.Extensions;
using System.Security.Claims;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 平台授权服务
    /// </summary>
    public class PlatAuthService(UserContextService UserContextService,
        ISysUserService SysUserService,
        ISysOnlineService SysOnlineService,
        IPlatRoleUserService PlatRoleUserService,
        IPlatRolePermissionService PlatRolePermissionService,
        IPlatMenuService PlatMenuService,
        LoginCacheService LoginCacheService) : IPlatAuthService, ITransient
    {
        /// <summary>
        /// 平台登录
        /// </summary>
        public async Task<PlatLoginOutDto> Login(PlatLoginDto data)
        {
            var result = new PlatLoginOutDto();
            var ip = HttpContextHelper.RequestIpv4;

            // 设备类型必须是已定义的枚举值：登录缓存 Key、在线表、Token claim 三处必须用同一个值，
            // 否则 token 里的 DeviceType 与缓存 Key 里的 DeviceType 不一致，后续每个请求都会查不到缓存而 401
            var deviceType = LoginSessionHelper.NormalizeDeviceType(data.DeviceType);

            // 校验账号密码
            var user = await CheckAndRetUser(data);
            var userId = user.Id;

            // 设置用户上下文（平台租户标识）
            UserContextService.InitData(userId, "PLATFORM", deviceType);

            // 不再按「同一个 IP 只留一个用户」清在线行：那会把同一台电脑/同一出口 IP 上
            // 其它账户的在线行直接置离线（多账号同时在线时在线用户页只剩一条）。
            //
            // 也不再尝试「同 IP 复用旧会话」：登录请求是匿名的，没有令牌里的会话标识（SessionId），
            // 登录缓存按会话分槽，匿名请求定位不到具体会话（原实现恒不命中）。
            // 现在统一「每次登录签发新会话」，由单点登录 / 设备单点登录开关负责收尾。

            // 获取平台角色
            var (roleIds, isSuperAdmin) = await PlatRoleUserService.GetRolesByUserId(user.Id);
            var roleIdsStr = string.Join(TokenEnum.SplitStr, roleIds);

            // 获取平台权限
            var permissions = await PlatRolePermissionService.GetListByRoleIds(roleIds)
                ?? new List<PlatRolePermissionOutDto>();
            var permissionIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.Id));
            // PermissionCode 由 PlatRolePermission.PlatMenu 计算而来（服务内已 Includes(PlatMenu)），
            // 这里过滤掉目录/页签类型菜单产生的空码，避免下发的权限码里混入空字符串。
            var permissionCodes = permissions.Select(x => x.PermissionCode)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct()
                .ToList();
            var menuIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.MenuId));

            // 被「是否可见」关掉的平台按钮：超管的按钮显隐不看权限码，靠这份黑名单压掉
            var hiddenPermissionCodes = await PlatMenuService.GetHiddenPermissionCodesAsync();

            // 平台令牌超时取「平台配置」里的 sys.jwtExpiredMinutes（TenantId=PLATFORM 行），
            // 没配置或配置非法时回落到 jwt.json 的 JWTSettings:ExpiredTime
            var expiredTime = RuntimeSettingHelper.ResolveJwtExpiredMinutes(PlatRolePermissionService.Db, RuntimeSettingHelper.PlatformScope);

            // 本次登录的会话标识：登录缓存按「租户:用户:设备类型:会话」存放，
            // 单点登录关闭时同一平台账号可以在多台设备同时在线，旧会话的令牌不会失效
            var loginSessionId = System.Guid.NewGuid().ToString("N");
            LoginCacheService.KeySegment = loginSessionId;

            // 构建Token
            var token = await BuildToken(user, roleIdsStr, permissionIds, menuIds, deviceType, expiredTime, loginSessionId);
            var refreshToken = JWTEncryption.GenerateRefreshToken(token, LoginSessionHelper.DefaultRefreshTokenMinutes);

            var loginTime = DateTime.Now;

            // 组装返回
            result.User = user;
            result.Token = token;
            result.RefreshToken = refreshToken;
            result.RoleIds = roleIds;
            result.PermissionIds = permissions.Select(x => x.Id).ToList();
            result.MenuIds = permissions.Select(x => x.MenuId).ToList();
            result.IP = ip ?? string.Empty;
            result.ExpiredTime = expiredTime;
            result.LoginTime = loginTime;
            result.PermissionCodes = permissionCodes;
            result.HiddenPermissionCodes = hiddenPermissionCodes;
            result.DeviceType = deviceType;
            result.IsSuperAdmin = isSuperAdmin;

            // 写入在线表
            var onlineId = await SysOnlineService.AddRtIdAsync(new SysOnlineSaveDto
            {
                TenantId = "PLATFORM",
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

            // 写入Redis缓存（使用LoginCacheDto统一格式）
            var redisCache = new LoginCacheDto
            {
                Token = token,
                RefreshToken = refreshToken,
                ExpiredTime = expiredTime,
                User = user,
                RoleIds = roleIds,
                PermissionIds = permissions.Select(x => x.Id).ToList(),
                PermissionCodes = permissionCodes,
                MenuIds = permissions.Select(x => x.MenuId).ToList(),
                OnlineId = onlineId,
                IP = ip ?? string.Empty,
                LoginTime = loginTime,
                DeviceType = deviceType,
                IsSuperAdmin = isSuperAdmin,
            };
            await LoginCacheService.SetLoginCacheAsync(redisCache);

            // 单点登录：同一平台账号只保留最新会话（开关在「平台管理 → 平台配置 → 单点登录」）
            if (await SingleLoginSwitch.IsEnabledAsync(PlatRolePermissionService.Db, SingleLoginSwitch.PlatformScope))
            {
                await LoginCacheService.RevokeUserSessionsAsync(SingleLoginSwitch.PlatformScope, userId, deviceType, loginSessionId);
            }

            // 一台设备同时只允许登录一个账户：作废同一设备上其他账户的登录缓存与在线行（平台配置可关闭）
            if (await DeviceSingleLoginSwitch.IsEnabledAsync(PlatRolePermissionService.Db))
            {
                await LoginSessionHelper.EnforceDeviceSingleAccountAsync(LoginCacheService, data.DeviceId, "PLATFORM", userId, deviceType, onlineId);
            }

            // 设置响应头
            await LoginCacheService.SetHeaderToken(token, refreshToken);

            return result;
        }

        /// <summary>
        /// 平台登出
        /// </summary>
        public async Task<bool> Logout()
        {
            // 清登录缓存并同步在线表状态（与租户登录共用同一套逻辑）
            await LoginSessionHelper.LogoutAsync(LoginCacheService);

            return true;
        }

        /// <summary>
        /// 从缓存转换回 PlatLoginOutDto
        /// </summary>
        private static PlatLoginOutDto AdaptCacheToResult(LoginCacheDto cache, SysUserOutDto user)
        {
            return new PlatLoginOutDto
            {
                Token = cache.Token,
                RefreshToken = cache.RefreshToken,
                ExpiredTime = cache.ExpiredTime,
                User = user,
                RoleIds = cache.RoleIds ?? [],
                PermissionIds = cache.PermissionIds ?? [],
                MenuIds = cache.MenuIds ?? [],
                PermissionCodes = cache.PermissionCodes ?? [],
                OnlineId = cache.OnlineId,
                IP = cache.IP ?? string.Empty,
                LoginTime = cache.LoginTime,
                DeviceType = cache.DeviceType,
                IsSuperAdmin = cache.IsSuperAdmin,
            };
        }

        /// <summary>
        /// 校验平台用户
        /// </summary>
        private async Task<SysUserOutDto> CheckAndRetUser(PlatLoginDto data)
        {
            var loginDto = data.Adapt<LoginDto>();
            var res = await SysUserService.CheckByLogin(loginDto);
            if (!res.IsOk)
            {
                throw Oops.Oh(res.ErrMsg);
            }

            var user = res.User.EnsureNotNull();

            // 服务账号（接口令牌/定时任务的机器身份）不允许登录界面
            if (user.UserType == SysUserTypeEnum.Service)
            {
                throw Oops.Oh($"账户 {user.UserName} 是服务账号，只能通过接口令牌调用，不能登录后台！");
            }

            // 只允许平台管理员或超级管理员登录
            if (user.UserType == SysUserTypeEnum.TenantUser)
            {
                throw Oops.Oh($"账户 {user.UserName} 不是平台管理员，请通过平台入口登录！");
            }

            switch (user.Status)
            {
                case SysUserEnum.WaitAudit:
                    throw Oops.Oh($"账户 {user.UserName} 正在审核中！");
                case SysUserEnum.Disabled:
                    throw Oops.Oh($"账户 {user.UserName} 已被禁用！");
                case SysUserEnum.Locked:
                    throw Oops.Oh($"账户 {user.UserName} 已被锁定！");
            }

            return user;
        }


        /// <summary>
        /// 构建平台JWT Token
        /// </summary>
        private static async Task<string> BuildToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, DeviceTypeEnum deviceType, int expiredMinutes, string? loginSessionId = null)
        {
            var claims = new Dictionary<string, object>
            {
                { ClaimTypes.NameIdentifier, user.Id },
                { ClaimTypes.Name, user.UserName ?? string.Empty },
                { TokenEnum.TenantId, "PLATFORM" },
                { TokenEnum.PlatformRoleIds, roleIds },
                { TokenEnum.PlatformPermissionIds, permissionIds },
                { TokenEnum.PlatformMenuIds, menuIds },
                { TokenEnum.IsPlatformUser, "true" },
                // 必须与登录缓存 Key、在线表中写入的 DeviceType 保持一致，否则后续请求查不到缓存
                { TokenEnum.DeviceType, deviceType },
                { TokenEnum.RoleIds, roleIds },
                { TokenEnum.PermissionIds, permissionIds },
                { TokenEnum.MenuIds, menuIds },
            };

            // 会话标识：登录缓存 Key 的最后一段，用于区分同一平台账号的多份登录会话
            if (!string.IsNullOrWhiteSpace(loginSessionId))
            {
                claims[TokenEnum.LoginSessionId] = loginSessionId!;
            }

            return JWTEncryption.Encrypt(claims, expiredMinutes);
        }
    }

    public interface IPlatAuthService
    {
        Task<PlatLoginOutDto> Login(PlatLoginDto data);
        Task<bool> Logout();
    }
}
