using Furion.DynamicApiController;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Reflection;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 用户信息
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "用户信息", Description = "用户信息")]
    public class SysUserController(ISysUserService SysUserService,
        ISysRoleUserService SysRoleUserService) : IBaseTController<SysUserSaveDto, SysUserOutDto, SysUserSearchDto>
    {

        /// <summary>
        /// 查询用户已分配的角色主键（编辑用户时回填角色多选框）
        /// </summary>
        /// <remarks>
        /// 用户列表接口不返回角色关联，编辑弹窗需要单独取一次；
        /// 返回的是 SYS_ROLE_USER 里的角色主键，前端再用角色列表把主键翻译成名称。
        /// </remarks>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<decimal>> GetRoles(UserIdRequest request)
        {
            var (roleIds, _) = await SysRoleUserService.GetRoleIdsByUserId(request.UserId);
            return roleIds ?? new List<decimal>();
        }

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysUserSaveDto data)
        {
            return await SysUserService.AddAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysUserService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<SysUserOutDto> Get(IdRequest request)
        {
            return await SysUserService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<SysUserOutDto>> List(SysUserSearchDto data)
        {
            // withTenant = true：租户侧只能看到本租户的用户。
            // 这里曾经传 false，绕过了服务层的租户范围过滤，而数据库层的全局过滤器是“放行全局行”的宽松规则
            // （TenantId 为空的行对所有租户可见），结果平台管理员账号 admin/guest/platadmin 全部泄漏给租户管理员。
            // 平台侧列表走 PlatUserController.List，不受影响。
            return await SysUserService.GetPageListAsync(data, true);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upd(SysUserSaveDto data)
        {
            return await SysUserService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysUserSaveDto> data)
        {
            return await SysUserService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 获取待审核的用户列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data)
        {
            return await SysUserService.GetWaitAudits(data);
        }

        /// <summary>
        /// 修改密码（只对平台管理员 / 租户管理员生效）
        /// </summary>
        /// <remarks>
        /// 界面上的「修改密码」按钮只在管理员身份下出现；服务层同样再判一次身份与租户范围，
        /// 避免有人直接调接口绕过界面限制。
        /// </remarks>
        /// <param name="data">目标用户主键 + 新密码（明文）</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> ChangePassword(SysUserPasswordDto data)
        {
            return await SysUserService.ChangePasswordAsync(data);
        }

        /// <summary>
        /// 用户主键集合 → “昵称(账号)”，供网格「详情」弹窗显示创建人/修改人
        /// </summary>
        /// <param name="request">用户主键集合</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<Dictionary<decimal, string>> Names(IdsRequest request)
        {
            return await SysUserService.GetDisplayNamesAsync(request);
        }

    }

}
