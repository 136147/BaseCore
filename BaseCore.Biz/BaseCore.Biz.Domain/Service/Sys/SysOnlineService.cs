using Dm;

using Mapster;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{

    /// <summary>
    /// SysOnline服务
    /// </summary>
    public class SysOnlineService : BaseServiceT<SysOnline, SysOnlineSaveDto, SysOnlineOutDto, SysOnlineSearchDto>, ISysOnlineService
    {
		public SysOnlineService()
		{

		}

        protected override async Task<(bool, string)> AddCheckBefore(SysOnlineSaveDto data)
        {
            // 只清理「同一个登录会话」的重复在线行（重试/并发重放导致同一 SessionId 被写两次），
            // 绝不按「用户 + 设备类型」批量下线：
            // 同一账号在两个浏览器里登录时，两次会话的 SessionId 不同，各自必须保留一条在线行；
            // 以前那种「有新在线行就把该用户该设备类型的在线行全部置离线」，
            // 会让先登录的那个浏览器根本查不到自己的在线行（登出时也就无从清理）。
            var query = Db.Queryable<SysOnline>()
                .NotDel()
                .Where(x => x.UserId == data.UserId
                            && x.DeviceType == data.DeviceType
                            && x.OnlineStatus == OnlineStatusEnum.Online);

            if (!string.IsNullOrWhiteSpace(data.TenantId))
            {
                query = query.Where(x => x.TenantId == data.TenantId);
            }

            // 老数据没有 SessionId（升级前写入），按「空会话」当成同一批处理
            query = string.IsNullOrWhiteSpace(data.SessionId)
                ? query.Where(x => x.SessionId == null || x.SessionId == "")
                : query.Where(x => x.SessionId == data.SessionId);

            var staleIds = await query.Select(x => x.Id).ToListAsync();
            foreach (var staleId in staleIds)
            {
                await Offline(staleId);
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 根据userid获取在线用户信息
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public SysOnlineOutDto GetOnlineUser(decimal userId, DeviceTypeEnum type = DeviceTypeEnum.Web)
        {
            var result = new SysOnlineOutDto();

            result = Db.Queryable<SysOnline>()
                .Where(x => x.OnlineStatus == OnlineStatusEnum.Online && x.UserId == userId && x.DeviceType == type && x.OnlineStatus == OnlineStatusEnum.Online)
                .NotDel()
                .Select(x => new SysOnlineOutDto
                {
                    Id = x.Id.SelectAll(),
                })
                .First();

            return result;
        }

        /// <summary>
        /// 根据userid获取在线用户信息
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public async Task<SysOnlineOutDto> GetOnlineUserAsync(decimal userId, DeviceTypeEnum type = DeviceTypeEnum.Web)
		{
			var result = new SysOnlineOutDto();

            result = await Db.Queryable<SysOnline>()
                .Where(x => x.OnlineStatus == OnlineStatusEnum.Online && x.UserId == userId && x.DeviceType == type && x.OnlineStatus == OnlineStatusEnum.Online)
                .NotDel()
                .Select(x => new SysOnlineOutDto
                {
                    Id = x.Id.SelectAll(),
                })
                .FirstAsync();

            return result;
		}

        /// <summary>
        /// 更新在线Token
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <param name="token"></param>
        /// <param name="refreshToken"></param>
        /// <returns></returns>
        public bool UpdToken(decimal id, string token, string refreshToken, bool newDb = false)
        {
            // 这里必须取实体而不是扁平 OutDto：Upd 是整行更新，OutDto 缺的列会被写成默认值
            var userOnline = Db.Queryable<SysOnline>().NotDel().Where(x => x.Id == id).First();
            if (userOnline == null)
            {
                return false;
            }

            userOnline.Token = token;
            userOnline.RefreshToken = refreshToken;
            userOnline.LastActiveTime = Db.GetDate();

            return Upd(userOnline.Adapt<SysOnlineSaveDto>());
        }

        /// <summary>
        /// 更新在线Token
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <param name="token"></param>
        /// <param name="refreshToken"></param>
        /// <returns></returns>
        public async Task<bool> UpdTokenAsync(decimal id, string token, string refreshToken)
        {
            // 同上：整行更新必须基于完整实体
            var userOnline = await Db.Queryable<SysOnline>().NotDel().Where(x => x.Id == id).FirstAsync();
            if (userOnline == null)
            {
                return false;
            }

            userOnline.Token = token;
            userOnline.RefreshToken = refreshToken;
            userOnline.LastActiveTime = Db.GetDate();
            return await UpdAsync(userOnline.Adapt<SysOnlineSaveDto>());
        }

        /// <summary>
        /// 按「租户 + 用户 + 设备类型 + 会话标识」更新在线行里的令牌（续期时缓存里没带在线行主键的兜底）
        /// </summary>
        /// <param name="tenantId">租户编码</param>
        /// <param name="userId">用户主键</param>
        /// <param name="deviceType">设备类型</param>
        /// <param name="sessionId">登录会话标识（SYS_ONLINE.SESSIONID），为空则取该账号最近一条在线行</param>
        /// <param name="token">新的访问令牌</param>
        /// <param name="refreshToken">新的刷新令牌</param>
        /// <returns>找到在线行并更新成功返回 true</returns>
        public async Task<bool> UpdTokenBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId, string token, string refreshToken)
        {
            if (string.IsNullOrWhiteSpace(tenantId) || userId <= 0 || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            var query = Db.Queryable<SysOnline>()
                .NotDel()
                .Where(x => x.TenantId == tenantId && x.UserId == userId && x.DeviceType == deviceType);

            // 会话标识在登录时就是登录缓存 Key 的最后一段，续期请求能把它从令牌载荷里读到；
            // 升级前的老会话没有这一段，就退化成「取这个账号最近一条在线行」
            query = string.IsNullOrWhiteSpace(sessionId)
                ? query.OrderBy(x => x.LoginTime, OrderByType.Desc)
                : query.Where(x => x.SessionId == sessionId);

            var userOnline = await query.FirstAsync();
            if (userOnline is null && !string.IsNullOrWhiteSpace(sessionId))
            {
                userOnline = await Db.Queryable<SysOnline>()
                    .NotDel()
                    .Where(x => x.TenantId == tenantId && x.UserId == userId && x.DeviceType == deviceType)
                    .OrderBy(x => x.LoginTime, OrderByType.Desc)
                    .FirstAsync();
            }

            if (userOnline is null)
            {
                return false;
            }

            userOnline.Token = token;
            userOnline.RefreshToken = refreshToken;
            userOnline.LastActiveTime = Db.GetDate();
            return await UpdAsync(userOnline.Adapt<SysOnlineSaveDto>());
        }

        /// <summary>
        /// 只刷「最后活跃时间」：任何已认证接口调用都会走到这里，所以只发一条 UPDATE，
        /// 不整行回写（整行回写要先按主键把实体读出来再整行写回，成本高一个数量级）。
        /// </summary>
        /// <param name="id">在线行主键</param>
        /// <param name="activeTime">活跃时间，不传取数据库当前时间</param>
        /// <returns>更新到行返回 true（行已下线/已删除时返回 false）</returns>
        public async Task<bool> UpdLastActiveAsync(decimal id, DateTime? activeTime = null)
        {
            if (id <= 0)
            {
                return false;
            }

            var now = activeTime ?? Db.GetDate();
            // 「最后活跃」与「最后心跳」是同一件事的两种说法（都是"这个会话最近还有动静"）：
            // 两列一起写，避免一个 60 秒节流刷新、另一个只在整行更新时才动，界面上出现两个对不上的时间。
            return await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline { LastActiveTime = now, LastHeartbeat = now })
                .Where(x => x.Id == id && x.OnlineStatus == OnlineStatusEnum.Online)
                .ExecuteCommandAsync() > 0;
        }

        /// <summary>
        /// 下线接口
        /// </summary>
        /// <remarks>
        /// 下线必须同时写「下线时间」并清空令牌：只有状态位变成 Offline 时，
        /// 在线行还会带着可用的 Token/RefreshToken，看起来像「还能用」，也不便审计。
        /// 这里用一条 UPDATE 完成，避免先读实体再整行回写（整行回写会把 LastActiveTime 也刷成现在）。
        /// </remarks>
        public async Task<bool> Offline(decimal id)
        {
            if (id <= 0)
            {
                return false;
            }

            var now = Db.GetDate();
            return await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
                    LogoutTime = now,
                    Token = "",
                    RefreshToken = "",
                    UpdatedId = UserContextService.UserId,
                })
                .Where(x => x.Id == id && x.OnlineStatus == OnlineStatusEnum.Online)
                .ExecuteCommandAsync() > 0;
        }

        /// <summary>
        /// 按「租户 + 用户 + 设备类型 + 会话标识」下线：登出时把本次会话的在线行置离线
        /// </summary>
        /// <remarks>
        /// 这是登出的兜底路径：登录缓存可能已经被挤号删掉（此时拿不到缓存里的 OnlineId），
        /// 但令牌里还带着 SessionId，按它仍然能定位到本会话的那一条在线行。
        /// </remarks>
        public async Task<bool> OfflineBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId)
        {
            if (userId <= 0)
            {
                return false;
            }

            var now = Db.GetDate();
            var update = Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
                    LogoutTime = now,
                    Token = "",
                    RefreshToken = "",
                    UpdatedId = userId,
                })
                .Where(x => x.UserId == userId
                            && x.DeviceType == deviceType
                            && x.OnlineStatus == OnlineStatusEnum.Online);

            if (!string.IsNullOrWhiteSpace(tenantId))
            {
                update = update.Where(x => x.TenantId == tenantId);
            }

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                update = update.Where(x => x.SessionId == sessionId);
            }

            return await update.ExecuteCommandAsync() > 0;
        }


        /// <summary>
        /// 下线接口
        /// </summary>
        /// <returns></returns>
        public async Task<bool> Offlines(decimal UserId, DeviceTypeEnum DeviceType)
        {
            var now = Db.GetDate();
            await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
                    LogoutTime = now,
                    Token = "",
                    RefreshToken = "",
                    UpdatedId = UserContextService.UserId,
                })
                .Where(x => x.UserId == UserId && x.DeviceType == DeviceType && x.OnlineStatus == OnlineStatusEnum.Online)
                .ExecuteCommandAsync();

            return true;
        }

        /// <summary>
        /// 单IP限制登录用户，同时只能存在一个用户
        /// </summary>
        /// <param name="ip"></param>
        /// <returns></returns>
        public async Task<SysOnlineOutDto> GetOnlineByIp(string ip)
        {
            var result = await Db.Queryable<SysOnline>()
                .NotDel()
                .Where(x => x.ClientIp == ip && x.OnlineStatus == OnlineStatusEnum.Online)
                .Select(x=>new SysOnlineOutDto
                {
                    Id = x.Id,
                },true)
                .FirstAsync();

            return result;
        }

        /// <summary>
        /// 检查当前IP是否已存在其他设备类型的登录信息，有则删除，避免一个IP多个Token出现的情况
        /// </summary>
        /// <remarks>
        /// 已废弃、不再被登录链路调用（AuthService / PlatAuthService 都移除了调用）。
        /// 原因：它把「同一 IP 上其它用户、或同账号其它设备类型」的在线行无条件置离线，
        /// 而内网/本机（127.0.0.1）多账户本来就共用一个出口 IP —— 于是在线用户页永远只剩最后一条记录。
        /// 同一账号重复登录由 LoginSessionHelper.TryReuseSessionAsync（同 IP 复用 / 换 IP 挤掉）
        /// 与「单点登录」「设备单点登录」两个开关负责；跨账户只在设备单点登录打开时按设备键互挤。
        /// 保留方法体仅为兼容外部可能的直接调用，新代码请勿使用。
        /// </remarks>
        [Obsolete("按 IP 清在线行会把同 IP 多账户的在线记录误删，登录链路已不再调用。")]
        public async Task<bool> CheckAnddelIpLogins(string ip)
        {
            var offlieneIds = await Db.Queryable<SysOnline>()
                .NotDel()
                .Where(x => x.ClientIp == ip 
                    && (x.UserId != UserContextService.UserId || x.DeviceType != UserContextService.DeviceType)
                    && x.OnlineStatus == OnlineStatusEnum.Online)
                .Select(x => x.Id)
                .ToListAsync();

            if (offlieneIds.Any())
            {
                await Db.Updateable<SysOnline>()
                    .SetColumns(x => new SysOnline
                    {
                        OnlineStatus = OnlineStatusEnum.Offline,
                        UpdatedId = UserContextService.UserId,
                    })
                    .Where(x => offlieneIds.Contains(x.Id))
                    .ExecuteCommandAsync();
            } 

            return true;
        }

	}


    public interface ISysOnlineService : IBaseServiceT<SysOnline, SysOnlineSaveDto, SysOnlineOutDto, SysOnlineSearchDto>
    {
        /// <summary>
        /// 根据userid获取在线用户信息
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        Task<SysOnlineOutDto> GetOnlineUserAsync(decimal userId, DeviceTypeEnum type = DeviceTypeEnum.Web);
        /// <summary>
        /// 更新在线Token
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="deviceType"></param>
        /// <param name="token"></param>
        /// <param name="refreshToken"></param>
        /// <returns></returns>
        Task<bool> UpdTokenAsync(decimal id, string token, string refreshToken);

        /// <summary>
        /// 按「租户 + 用户 + 设备类型 + 会话标识」更新在线行里的令牌（续期时缓存里没带在线行主键的兜底）
        /// </summary>
        /// <param name="tenantId">租户编码</param>
        /// <param name="userId">用户主键</param>
        /// <param name="deviceType">设备类型</param>
        /// <param name="sessionId">登录会话标识（SYS_ONLINE.SESSIONID），为空则取该账号最近一条在线行</param>
        /// <param name="token">新的访问令牌</param>
        /// <param name="refreshToken">新的刷新令牌</param>
        /// <returns>找到在线行并更新成功返回 true</returns>
        Task<bool> UpdTokenBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId, string token, string refreshToken);

        /// <summary>
        /// 只刷「最后活跃时间」（已认证接口调用时由登录缓存服务节流调用）
        /// </summary>
        Task<bool> UpdLastActiveAsync(decimal id, DateTime? activeTime = null);
        /// <summary>
        /// 下线接口
        /// </summary>
        /// <returns></returns>
        Task<bool> Offline(decimal id);

        /// <summary>
        /// 按「租户 + 用户 + 设备类型 + 会话标识」下线（登出兜底：缓存已删时按令牌里的 SessionId 定位在线行）
        /// </summary>
        Task<bool> OfflineBySessionAsync(string tenantId, decimal userId, DeviceTypeEnum deviceType, string? sessionId);
        /// <summary>
        /// 单IP限制登录用户，同时只能存在一个用户
        /// </summary>
        /// <param name="ip"></param>
        /// <returns></returns>
        Task<SysOnlineOutDto> GetOnlineByIp(string ip);
        /// <summary>
        /// 检查当前IP是否已存在其他设备类型的登录信息，有则删除，避免一个IP多个Token出现的情况
        /// </summary>
        /// <remarks>已废弃：登录链路不再调用，见实现处的说明。</remarks>
        [Obsolete("按 IP 清在线行会把同 IP 多账户的在线记录误删，登录链路已不再调用。")]
        Task<bool> CheckAnddelIpLogins(string ip);
    }

}
