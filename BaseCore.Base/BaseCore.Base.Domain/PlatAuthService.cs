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
            var deviceType = NormalizeDeviceType(data.DeviceType);

            // 校验账号密码
            var user = await CheckAndRetUser(data);
            var userId = user.Id;

            // 设置用户上下文（平台租户标识）
            UserContextService.InitData(userId, "PLATFORM", deviceType);

            // 检查当前IP是否已存在登录信息
            await SysOnlineService.CheckAnddelIpLogins(ip);

            // 缓存中检查是否存在登录信息
            var cacheData = await LoginCacheService.GetLoginCacheAsync<LoginCacheDto>();
            if (cacheData != null)
            {
                if (cacheData.IP == ip)
                {
                    var (isValid, _, _) = JWTEncryption.Validate(cacheData.Token);
                    if (isValid)
                    {
                        // 从缓存转换回 PlatLoginOutDto
                        return AdaptCacheToResult(cacheData, user);
                    }
                }
                else
                {
                    await LoginCacheService.DelLoginCache(cacheData.OnlineId);
                }
            }

            // 检查在线表中是否存在
            var onlineData = await SysOnlineService.GetOnlineUserAsync(userId);
            if (onlineData != null)
            {
                await SysOnlineService.Offline(onlineData.Id);
            }

            // 获取平台角色
            var (roleIds, isSuperAdmin) = await PlatRoleUserService.GetRolesByUserId(user.Id);
            var roleIdsStr = string.Join(TokenEnum.SplitStr, roleIds);

            // 获取平台权限
            var permissions = await PlatRolePermissionService.GetListByRoleIds(roleIds)
                ?? new List<PlatRolePermissionOutDto>();
            var permissionIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.Id));
            var permissionCodes = permissions.Select(x => x.PermissionCode ?? string.Empty).Distinct().ToList();
            var menuIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.MenuId));

            // 构建Token
            var token = await BuildToken(user, roleIdsStr, permissionIds, menuIds, deviceType);
            var refreshToken = JWTEncryption.GenerateRefreshToken(token, 7 * 24 * 60);

            var expiredTime = JWTConfigHelper.ExpiredTime;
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
            result.DeviceType = deviceType;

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

            // 设置响应头
            await LoginCacheService.SetHeaderToken(token, refreshToken);

            return result;
        }

        /// <summary>
        /// 平台登出
        /// </summary>
        public async Task<bool> Logout()
        {
            var isLogin = await LoginCacheService.CheckIsLoginAsync();
            if (isLogin)
            {
                await LoginCacheService.DelLoginCache();
            }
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

            // 只允许平台管理员或超级管理员登录
            if (user.UserType == SysUserTypeEnum.TenantUser)
            {
                throw Oops.Oh($"账户 {user.UserName} 不是平台管理员，请通过家族入口登录！");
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
        /// 归一化登录设备类型：把未定义的枚举值（例如客户端传 0）纠正为 Web，
        /// 保证登录缓存 Key、在线表、Token claim 三处始终使用同一个合法值
        /// </summary>
        private static DeviceTypeEnum NormalizeDeviceType(DeviceTypeEnum deviceType)
        {
            return Enum.IsDefined(typeof(DeviceTypeEnum), deviceType) ? deviceType : DeviceTypeEnum.Web;
        }

        /// <summary>
        /// 构建平台JWT Token
        /// </summary>
        private static async Task<string> BuildToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, DeviceTypeEnum deviceType)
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

            return JWTEncryption.Encrypt(claims);
        }
    }

    public interface IPlatAuthService
    {
        Task<PlatLoginOutDto> Login(PlatLoginDto data);
        Task<bool> Logout();
    }
}
