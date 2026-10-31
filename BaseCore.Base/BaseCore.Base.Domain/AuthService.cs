
using Azure.Core;

using BaseCore.Redis;
using Furion.DataEncryption;
using Furion.DataValidation;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using Mapster;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SqlSugar.Extensions;
using System.Net;
using System.Security.Claims;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 授权服务
    /// </summary>
    public class AuthService(UserContextService UserContextService,
        ISysNumberRuleService SysNumberRuleService,
        ISysUserService SysUserService,
        ISysOnlineService SysOnlineService,
        ISysTenantService SysTenantService,
        ISysRolePermissionService SysRolePermissionService,
        LoginCacheService LoginCacheService,
        ISysTenantUserService SysTenantUserService,
        ISysConfigService SysConfigService,
        ISysRoleUserService SysRoleUserService) : IAuthService, ITransient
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

            // 平台管理员不允许通过租户登录入口登录
            if (user.UserType != SysUserTypeEnum.TenantUser)
            {
                throw Oops.Oh($"账户 {user.UserName} 是平台管理员，请通过平台管理后台登录！");
            }

            // 获取租户信息
            var tenant = await SysTenantService.GetByTenantId(data.TenantId);
            if (tenant == null)
            {
                throw Oops.Oh($"无效登录信息！");
            }

            // 设备类型归一化：保证登录缓存 Key、在线表、Token claim 使用同一个合法值
            var deviceType = NormalizeDeviceType(data.DeviceType);

            // 设置用户缓存
            UserContextService.InitData(userId, data.TenantId, deviceType);

            if (!await SysTenantUserService.CheckUserHasPermision())
            {
                throw Oops.Oh($"账户 {user.UserName} 无权限访问家族 {tenant.Name}！");
            }

            // 检查当前IP是否已存在登录信息，有则删除旧登录信息，避免一个IP多个Token出现的情况
            await SysOnlineService.CheckAnddelIpLogins(ip);

            // 缓存中检查是否存在登录信息
            var cacheData = await LoginCacheService.GetLoginCacheAsync<LoginCacheDto>();
            if (cacheData != null)
            {
                result = cacheData;

                // 要不要校验Token有效性
                // 校验配置，是否允许同时多IP登录
                if (cacheData.IP == ip)
                {
                    // 检查Token的有效性
                    var (isValid, jsonWebToken, validationResult) = JWTEncryption.Validate(cacheData.Token);
                    if (isValid)
                    {
                        return result;
                    }
                }
                else
                {
                    // 校验配置，是否允许挤掉别人
                    // 默认挤掉别人
                    await LoginCacheService.DelLoginCache(cacheData.OnlineId);
                }
            }

            // 检查当前用户-在线表中是否存在登录信息
            var onlineData = await SysOnlineService.GetOnlineUserAsync(userId);
            if (onlineData != null)
            {
                // 直接下线，重新授权，避免数据错乱
                await SysOnlineService.Offline(onlineData.Id);
            }

            // 获取顶层组织信息(不做)

            // 角色
            var roleInfo = await SysRoleUserService.GetRoleIdsByUserId(user.Id);
            var roleIds = roleInfo.Ids;
            var roleIdsStr = string.Join(TokenEnum.SplitStr, roleIds);

            // 权限信息
            var permissions = await SysRolePermissionService.GetListByRoleIds(roleIds) ?? new List<SysRolePermissionOutDto>();
            var permissionIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.Id));
            var permissionCodes = permissions.Select(x => x.PermissionCode ?? string.Empty).Distinct().ToList();

            // 授权菜单
            var menuIds = string.Join(TokenEnum.SplitStr, permissions.Select(x => x.MenuId));

            // 构建Token
            if (string.IsNullOrWhiteSpace(token))
            {
                token = await BuildToken(user, roleIdsStr, permissionIds, menuIds, tenant, deviceType);
            }
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                refreshToken = await BuildRefreshToken(token);
            }

            var expiredTime = JWTConfigHelper.ExpiredTime;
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
            result.DeviceType = deviceType;
            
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
            });
            result.OnlineId = onlineId;

            // Token直接写入缓存，做登出的校验
            var redisCache = result.Adapt<LoginCacheDto>();
            redisCache.IsSuperAdmin = roleInfo.IsSuperAdmin;

            await LoginCacheService.SetLoginCacheAsync(redisCache);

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
            var isLogin = await LoginCacheService.CheckIsLoginAsync();
            if (isLogin)
            {
                // 清理用户在线表，修改在线状态
                await LoginCacheService.DelLoginCache();
            }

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
                throw Oops.Oh($"家族 {data.TenantId} 不存在！");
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
                throw Oops.Oh(res.ErrMsg);
            }

            // 获取用户信息
            var user = res.User.EnsureNotNull();

            switch (user.Status)
            {
                case SysUserEnum.WaitAudit:
                    throw Oops.Oh($"账户 {user.UserName} 正在审核中，请耐心等待！");
                case SysUserEnum.Normal:
                    break;
                case SysUserEnum.Disabled:
                    throw Oops.Oh($"账户 {user.UserName} 已被禁用，请联系管理员！");
                case SysUserEnum.Locked:
                    throw Oops.Oh($"账户 {user.UserName} 已被锁定，请联系管理员！");
                default:
                    break;
            }

            return user;
        }

        #endregion

        #region Token相关

        /// <summary>
        /// 归一化登录设备类型：把未定义的枚举值（例如客户端传 0）纠正为 Web，
        /// 保证登录缓存 Key、在线表、Token claim 三处始终使用同一个合法值
        /// </summary>
        private static DeviceTypeEnum NormalizeDeviceType(DeviceTypeEnum deviceType)
        {
            return Enum.IsDefined(typeof(DeviceTypeEnum), deviceType) ? deviceType : DeviceTypeEnum.Web;
        }

        /// <summary>
        /// 构建token
        /// </summary>
        /// <param name="user"></param>
        /// <param name="deviceType"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public async Task<string> BuildToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, SysTenantOutDto tenant, DeviceTypeEnum deviceType)
        {
            var result = string.Empty;

            result = JWTEncryption.Encrypt(BuildAccessToken(user, roleIds, permissionIds, menuIds, tenant , deviceType));

            return result;
        }

        private Dictionary<string, object> BuildAccessToken(SysUserOutDto user, string roleIds, string permissionIds, string menuIds, SysTenantOutDto tenant, DeviceTypeEnum deviceType)
        {
            var result = new Dictionary<string, object>();

            result.Add(ClaimTypes.NameIdentifier, user.Id);
            result.Add(ClaimTypes.Name, user.UserName ?? string.Empty);
            result.Add(TokenEnum.RoleIds, roleIds);
            result.Add(TokenEnum.PermissionIds, permissionIds);
            result.Add(TokenEnum.MenuIds, menuIds);
            result.Add(TokenEnum.TenantId, tenant.Code.ToStringN());
            result.Add(TokenEnum.DeviceType, deviceType);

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
        private int GetRefreshTokenDay()
        {
            // 默认 7 天，单位分钟
            var result = 7 * 24 * 60;

            // JWTSettings:RfExpiredDay 单位是天，RedisExpiredTime 已换算成分钟（RfExpiredDay * 24 * 60）
            if (JWTConfigHelper.RfExpiredDay > 0)
            {
                var minutes = JWTConfigHelper.RedisExpiredTime;
                if (minutes > 0)
                {
                    result = minutes;
                }
            }

            return result;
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

    }

}
