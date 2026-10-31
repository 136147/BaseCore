using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 平台管理员管理
    /// </summary>
    [ApiDescriptionSettings("平台服务", Tag = "平台管理员", Description = "平台管理员用户管理")]
    public class PlatUserController(ISysUserService SysUserService,
        IPlatRoleUserService PlatRoleUserService) : IDynamicApiController
    {
        /// <summary>
        /// 获取平台管理员列表
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysUserOutDto>> List(SysUserSearchDto data)
        {
            return await SysUserService.GetPageListAsync(data, false);
        }

        /// <summary>
        /// 新增平台管理员
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Add(SysUserSaveDto data)
        {
            data.UserType = SysUserTypeEnum.PlatformAdmin;
            data.TenantId = "PLATFORM";
            data.Status = SysUserEnum.Normal;
            return await SysUserService.AddAsync(data);
        }

        /// <summary>
        /// 删除平台管理员
        /// </summary>
        [HttpPost]
        public async Task<bool> Del(decimal id)
        {
            return await SysUserService.DelByIdsAsync(new List<decimal> { id });
        }

        /// <summary>
        /// 分配平台角色
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> AssignRoles(PlatRoleUserSaveDto data)
        {
            // 先删除旧的角色关联
            var allList = await PlatRoleUserService.GetListAsync(new PlatRoleUserSearchDto(), false);
            var toDelete = allList.Where(x => x.UserId == data.UserId).ToList();
            if (toDelete.Any())
            {
                await PlatRoleUserService.DelByIdsAsync(toDelete.Select(x => x.Id).ToList());
            }

            return await PlatRoleUserService.AddAsync(data);
        }

        /// <summary>
        /// 获取用户的平台角色
        /// </summary>
        [HttpGet]
        public async Task<List<decimal>> GetRoles(decimal userId)
        {
            return await PlatRoleUserService.GetRoleIdsByUserId(userId);
        }
    }
}
