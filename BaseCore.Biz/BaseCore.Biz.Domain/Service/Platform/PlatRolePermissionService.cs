using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using Mapster;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 平台角色-菜单权限服务
    /// </summary>
    public class PlatRolePermissionService : BaseServiceT<PlatRolePermission, PlatRolePermissionSaveDto, PlatRolePermissionOutDto, PlatRolePermissionSearchDto>, IPlatRolePermissionService, ITransient
    {
        /// <summary>
        /// 根据角色ID列表获取权限
        /// </summary>
        public async Task<List<PlatRolePermissionOutDto>> GetListByRoleIds(List<decimal> roleIds)
        {
            if (roleIds == null || !roleIds.Any())
                return [];

            // 必须 Includes(PlatMenu)：PlatRolePermission.PermissionCode 是
            // `this.PlatMenu?.PermissionCode` 的计算属性，不加载导航时恒为 null，
            // 平台账号登录后下发的权限码会全空，接口级授权恒 403。
            // 另外不能用 `Select(x => new ... { Id = x.Id }, true)` 投影，
            // 投影会把导航属性丢掉，改为先取实体再 Adapt。
            var datas = await DbNow.Queryable<PlatRolePermission>()
                .Includes(x => x.PlatMenu)
                .NotDel()
                .Where(x => roleIds.Contains(x.MstId))
                .ToListAsync();

            var result = new List<PlatRolePermissionOutDto>(datas.Count);
            foreach (var item in datas)
            {
                var dto = item.Adapt<PlatRolePermissionOutDto>();
                // 派生列：OutDto 是扁平契约，不再继承实体，计算属性需要显式赋值
                dto.PermissionCode = item.PlatMenu?.PermissionCode;
                result.Add(dto);
            }

            return result;
        }

        /// <summary>
        /// 平台角色授权弹窗的数据：全量平台菜单树（含按钮）+ 该角色已勾选的菜单主键
        /// </summary>
        /// <remarks>
        /// 查询口径与 <see cref="GetListByRoleIds"/> 一致（平台侧不带租户过滤，
        /// 种子数据的 PLAT_ROLE_PERMISSION/PALT_MENU 归属是 <c>PLATFORM</c>）。
        /// </remarks>
        public async Task<RoleAuthorizeOut> GetRoleAuthorizeAsync(decimal roleId)
        {
            EnsureCanAuthorize();

            var role = await GetAuthorizeRoleAsync(roleId);

            var menus = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            var granted = await DbNow.Queryable<PlatRolePermission>()
                .NotDel()
                .Where(x => x.MstId == role.Id)
                .Select(x => x.MenuId)
                .ToListAsync();

            var flat = menus.Select(x => new RoleAuthorizeMenuOut
            {
                Id = x.Id,
                MstId = x.MstId,
                Code = x.Code,
                Name = x.Name,
                PermissionCode = x.PermissionCode,
                Type = (int)x.Type,
                IsVisible = x.IsVisible,
                OrderNo = x.OrderNo
            }).ToList();

            return new RoleAuthorizeOut
            {
                RoleId = role.Id,
                RoleName = role.Name,
                RoleDescription = role.Code,
                // 只有超级管理员角色是“系统控制、不可改”，审计员/运营人员这类内置角色允许在界面调整
                IsBuiltIn = role.IsSuperAdmin,
                MenuIds = granted,
                Menus = BuildAuthorizeTree(flat, 0)
            };
        }

        /// <summary>
        /// 保存平台角色授权：按“勾选结果全量覆盖”做增/删差集，单事务提交
        /// </summary>
        public async Task<bool> SaveRoleAuthorizeAsync(RoleAuthorizeSaveDto data)
        {
            EnsureCanAuthorize();

            if (data is null || data.RoleId <= 0)
            {
                throw Oops.Err(400, "请选择要授权的角色");
            }

            var role = await GetAuthorizeRoleAsync(data.RoleId);
            if (role.IsSuperAdmin)
            {
                throw Oops.Err(400, "超级管理员角色的权限由系统控制，不允许在界面修改");
            }

            var userId = UserContextService.UserId;

            // 只接受真实存在的菜单，避免前端旧缓存里的已删菜单被写进来
            var wanted = (data.MenuIds ?? new List<decimal>()).Where(x => x > 0).Distinct().ToList();
            var validMenuIds = wanted.Count == 0
                ? new List<decimal>()
                : await DbNow.Queryable<PlatMenu>().NotDel().Where(x => wanted.Contains(x.Id)).Select(x => x.Id).ToListAsync();

            var existing = await DbNow.Queryable<PlatRolePermission>()
                .NotDel()
                .Where(x => x.MstId == role.Id)
                .ToListAsync();

            var existingMenuIds = existing.Select(x => x.MenuId).ToHashSet();
            var toAdd = validMenuIds.Where(x => !existingMenuIds.Contains(x)).ToList();
            var toDelIds = existing.Where(x => !validMenuIds.Contains(x.MenuId)).Select(x => x.Id).ToList();

            if (toAdd.Count == 0 && toDelIds.Count == 0)
            {
                return true;
            }

            DbNow.Ado.BeginTran();
            try
            {
                if (toDelIds.Count > 0)
                {
                    await DbNow.Updateable<PlatRolePermission>()
                        .SetColumns(x => new PlatRolePermission { IsDeleted = true, UpdatedId = userId })
                        .Where(x => toDelIds.Contains(x.Id))
                        .ExecuteCommandAsync();
                }

                if (toAdd.Count > 0)
                {
                    var rows = toAdd.Select(menuId => new PlatRolePermission
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = role.Id,
                        MenuId = menuId,
                        TenantId = "PLATFORM",
                        OrgId = 0,
                        IsEnabled = true,
                        IsDeleted = false,
                        CreatedId = userId,
                        UpdatedId = 0
                    }).ToList();

                    await DbNow.Insertable(rows).ExecuteCommandAsync();
                }

                DbNow.Ado.CommitTran();
            }
            catch
            {
                DbNow.Ado.RollbackTran();
                throw;
            }

            return true;
        }

        /// <summary>
        /// 取可授权的平台角色
        /// </summary>
        private async Task<PlatRole> GetAuthorizeRoleAsync(decimal roleId)
        {
            var role = await DbNow.Queryable<PlatRole>()
                .NotDel()
                .Where(x => x.Id == roleId)
                .FirstAsync();

            if (role is null)
            {
                throw Oops.Err(404, "角色不存在或已删除");
            }

            return role;
        }

        /// <summary>
        /// 维护平台角色授权只对平台身份开放
        /// </summary>
        /// <remarks>
        /// <c>JwtHandler</c> 已经会拦住“非平台身份访问 Plat* 控制器”，
        /// 这里再显式判一次，避免以后调整控制器命名/跳过列表时把平台授权接口暴露给租户账号。
        /// </remarks>
        private void EnsureCanAuthorize()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return;
            }

            if (UserContextService.UserId <= 0)
            {
                throw Oops.Err(401, "登录信息已失效，请重新登录");
            }

            throw Oops.Err(403, "只有平台管理员可以维护平台角色授权");
        }

        /// <summary>
        /// 把扁平菜单列表按 MstId 组织成树（子节点按 OrderNo、Id 排序）
        /// </summary>
        private static List<RoleAuthorizeMenuOut> BuildAuthorizeTree(List<RoleAuthorizeMenuOut> menus, decimal parentId)
        {
            return menus
                .Where(x => x.MstId == parentId)
                .OrderBy(x => x.OrderNo)
                .ThenBy(x => x.Id)
                .Select(x => new RoleAuthorizeMenuOut
                {
                    Id = x.Id,
                    MstId = x.MstId,
                    Code = x.Code,
                    Name = x.Name,
                    PermissionCode = x.PermissionCode,
                    Type = x.Type,
                    IsVisible = x.IsVisible,
                    OrderNo = x.OrderNo,
                    Children = BuildAuthorizeTree(menus, x.Id)
                })
                .ToList();
        }
    }

    public interface IPlatRolePermissionService : IBaseServiceT<PlatRolePermission, PlatRolePermissionSaveDto, PlatRolePermissionOutDto, PlatRolePermissionSearchDto>
    {
        Task<List<PlatRolePermissionOutDto>> GetListByRoleIds(List<decimal> roleIds);

        /// <summary>
        /// 平台角色授权弹窗数据（全量菜单树 + 已勾选菜单）
        /// </summary>
        Task<RoleAuthorizeOut> GetRoleAuthorizeAsync(decimal roleId);

        /// <summary>
        /// 保存平台角色授权（全量覆盖）
        /// </summary>
        Task<bool> SaveRoleAuthorizeAsync(RoleAuthorizeSaveDto data);
    }
}
