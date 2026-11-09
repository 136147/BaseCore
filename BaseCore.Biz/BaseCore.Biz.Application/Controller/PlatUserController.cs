using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Mvc;

namespace BaseCore.Biz.Application.Controller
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
            // withTenant = true：平台身份登录时 HttpContextHelper.TenantId == "PLATFORM"，只列平台管理员；
            // 传 false 会把所有租户的用户都列出来（历史缺陷）。
            return await SysUserService.GetPageListAsync(data, true);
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
        /// 修改平台管理员（账号/姓名/状态/密码/角色）
        /// </summary>
        [HttpPost]
        [UnitOfWork]
        public async Task<bool> Upd(SysUserSaveDto data)
        {
            // 平台管理员的归属列固定 PLATFORM，不让前端改
            data.UserType = SysUserTypeEnum.PlatformAdmin;
            data.TenantId = "PLATFORM";
            return await SysUserService.UpdAsync(data);
        }

        /// <summary>
        /// 删除平台管理员
        /// </summary>
        [HttpPost]
        public async Task<bool> Del(IdRequest request)
        {
            return await SysUserService.DelByIdsAsync(new List<decimal> { request.Id });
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
        [HttpPost]
        public async Task<List<decimal>> GetRoles(UserIdRequest request)
        {
            return await PlatRoleUserService.GetRoleIdsByUserId(request.UserId);
        }
    }
}
