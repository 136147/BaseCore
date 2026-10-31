using BaseCore.DBCore.Domain.Method;
using Furion.DatabaseAccessor;
using Furion.FriendlyException;
using Mapster;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 用户信息服务类，提供用户信息相关的业务逻辑处理方法
    /// </summary>
    public class SysUserService : BaseServiceT<SysUser, SysUserSaveDto, SysUserOutDto, SysUserSearchDto>, ISysUserService
    {
        /// <summary>
        /// 登录失败统一提示：不区分“账号不存在”与“密码错误”，避免账号枚举
        /// </summary>
        private const string LoginFailedMessage = "账号或密码错误";

        protected override async Task<(bool, string)> AddCheckBefore(SysUserSaveDto data)
        {
            var result = (true, string.Empty);

            // 检查是否已存在相同的用户名
            var exists = await Db.Queryable<SysUser>()
                .Where(x => x.UserName == data.UserName
                    || x.Phone == data.Phone
                    || x.Email == data.Email
                    || x.UserCode == data.UserCode)
                .IsActived()
                .AnyAsync();

            result = exists ? (false, "用户名、邮箱或手机号已存在！") : result;

            return result;
        }

        /// <summary>
        /// 获取用户信息列表
        /// </summary>
        /// <returns></returns>
        public async Task<List<SysUserOutDto>> GetSysUsers()
        {
            var SysUsers = await Db.Queryable<SysUser>()
                .AddUser()
                .ToListAsync();
            return SysUsers.Adapt<List<SysUserOutDto>>();
        }

        public override async Task<PagedRes<SysUserOutDto>> GetPageListAsync(SysUserSearchDto data, bool withTenant = true)
        {
            // 平台管理员需要跨租户管理用户，可以看到全部；租户用户只能看到本租户的用户。
            // 原实现无条件关闭租户过滤（withTenant = false），导致租户接口能列出所有租户的用户。
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            withTenant = !isPlatformUser;

            return await base.GetPageListAsync(data, withTenant);
        }

        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<SysUserOutDto> GetUserInfo(LoginDto data)
        {
            var result = new SysUserOutDto();
            result = await Db.Queryable<SysUser>()
               .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
               .NotDel()
               .IsActived()
               .Select(x => new SysUserOutDto
               {
                   Id = x.Id.SelectAll(),
               })
               .FirstAsync();

            return result;
        }

        /// <summary>
        /// 检查用户是否存在和密码，存在则返回用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<(bool IsOk, string ErrMsg, SysUserOutDto? User)> CheckByLogin(LoginDto data)
        {
            // 用户
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .AddUser()
                .IsActived()
                .FirstAsync();

            if (user == null)
            {
                // 防账号枚举：账号不存在时也做一次等价的哈希计算，避免通过响应时间区分账号是否存在
                PasswordHelper.MockVerify(data.Password);

                return (false, LoginFailedMessage, null);
            }

            // 检查密码
            var isOk = PasswordHelper.VerifyPassword(data.Password, user.Password);
            if (!isOk)
            {
                // 与“账号不存在”返回同一提示，避免账号枚举
                return (false, LoginFailedMessage, null);
            }

            return (true, string.Empty, user.Adapt<SysUserOutDto>());
        }

        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> CheckByAccount(LoginDto data)
        {
            var result = true;
            result = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .NotDel()
                .IsActived()
                .AnyAsync();

            return result;
        }

        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> CheckByPsw(LoginDto data)
        {
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account)
                    )
                .NotDel()
                .IsActived()
                .FirstAsync();

            // 原实现未判空，用户不存在时 user.Password 直接抛 NRE
            if (user == null)
            {
                PasswordHelper.MockVerify(data.Password);
                return false;
            }

            return PasswordHelper.VerifyPassword(data.Password, user.Password);
        }

        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<SysUserOutDto?> GetByAccount(LoginDto data)
        {
            // 密码是加盐哈希（salt:hash），每次加盐随机，无法在 SQL 里用等值比较，
            // 原实现 `x.Password == PasswordHelper.HashPassword(...)` 永远不成立且恒返回 null。
            // 正确做法：先按账号取回实体（带密码），再用 VerifyPassword 校验。
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .NotDel()
                .IsActived()
                .FirstAsync();

            if (user == null)
            {
                PasswordHelper.MockVerify(data.Password);
                return null;
            }

            return PasswordHelper.VerifyPassword(data.Password, user.Password)
                ? user.Adapt<SysUserOutDto>()
                : null;
        }

        /// <summary>
        /// 获取待审核的用户信息列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data)
        {
            data = data ?? new SysUserSearchDto();

            var result = await DbNow.Queryable<SysUser>()
                    .NotDel()
                    .WithTenant()
                    .Where(data)
                    .Select(x => new SysUserOutDto
                    {
                        Id = x.Id,
                    }, true)
                    .ToPageListAsync(data);

            return result;
        }

        /// <summary>
        /// 注册新用户
        /// </summary>
        public async Task<bool> RegisterAsync(RegisterDto data)
        {
            var exists = await Db.Queryable<SysUser>()
                .Where(x => x.UserCode == data.Account
                    || x.Phone == data.Account
                    || x.Email == data.Account)
                .NotDel()
                .IsActived()
                .AnyAsync();

            if (exists)
            {
                throw Oops.Oh($"账号 {data.Account} 已存在！");
            }

            // 获取用户编号


            var saveDto = new SysUserSaveDto
            {
                UserCode = data.Account,
                UserName = data.Account,
                NickName = data.Account,
                Password = PasswordHelper.HashPassword(data.Password),
                Status = SysUserEnum.WaitAudit,
                TenantId = data.TenantId,
                Phone = data.Account,
            };

            return await AddAsync(saveDto);
        }

    }

    public interface ISysUserService : IBaseServiceT<SysUser, SysUserSaveDto, SysUserOutDto, SysUserSearchDto>
    {
        /// <summary>
        /// 获取用户信息列表
        /// </summary>
        /// <returns></returns>
        Task<List<SysUserOutDto>> GetSysUsers();
        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<SysUserOutDto> GetUserInfo(LoginDto data);
        /// <summary>
        /// 检查用户是否存在和密码，存在则返回用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<(bool IsOk, string ErrMsg, SysUserOutDto? User)> CheckByLogin(LoginDto data);
        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> CheckByAccount(LoginDto data);
        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> CheckByPsw(LoginDto data);
        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<SysUserOutDto?> GetByAccount(LoginDto data);
        /// <summary>
        /// 获取待审核的用户信息列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data);

        /// <summary>
        /// 注册新用户
        /// </summary>
        Task<bool> RegisterAsync(RegisterDto data);
        
    }
}
