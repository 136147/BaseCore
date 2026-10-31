using Dm;

using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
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
            var result = (true, string.Empty);

            // 检查是否已经存在了当前租户和用户的在线数据
            var isExist = await Db.Queryable<SysOnline>()
                .NotDel()
                .AnyAsync(x => x.UserId == data.UserId && x.OnlineStatus == OnlineStatusEnum.Online && x.DeviceType == data.DeviceType);
            if (isExist)
            {
                // 下线
                await Offlines(data.UserId.ToDecimalN(), data.DeviceType);

                // result = (false, $"当前设备已在线"); // 报错
            }
            return result;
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
            // 更新Token
            var userOnline = GetById(id);
            if (userOnline == null)
            {
                return false;
            }

            userOnline.Token = token;
            userOnline.RefreshToken = refreshToken;
            userOnline.LastActiveTime = Db.GetDate();

            return Upd(userOnline);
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
            // 更新Token
            var userOnline = GetById(id);
            if (userOnline == null)
            {
                return false;
            }

            userOnline.Token = token;
            userOnline.RefreshToken = refreshToken;
            userOnline.LastActiveTime = Db.GetDate();
            return await UpdAsync(userOnline);
        }

        /// <summary>
        /// 下线接口
        /// </summary>
        /// <returns></returns>
        public async Task<bool> Offline(decimal id)
        {
            var onlineUser = await GetByIdAsync(id);
            if (onlineUser != null)
            {
                onlineUser.OnlineStatus = OnlineStatusEnum.Offline;
                await UpdAsync(onlineUser);
            }

            return true;
        }


        /// <summary>
        /// 下线接口
        /// </summary>
        /// <returns></returns>
        public async Task<bool> Offlines(decimal UserId, DeviceTypeEnum DeviceType)
        {
            await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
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
        /// 下线接口
        /// </summary>
        /// <returns></returns>
        Task<bool> Offline(decimal id);
        /// <summary>
        /// 单IP限制登录用户，同时只能存在一个用户
        /// </summary>
        /// <param name="ip"></param>
        /// <returns></returns>
        Task<SysOnlineOutDto> GetOnlineByIp(string ip);
        /// <summary>
        /// 检查当前IP是否已存在其他设备类型的登录信息，有则删除，避免一个IP多个Token出现的情况
        /// </summary>
        Task<bool> CheckAnddelIpLogins(string ip);
    }

}
