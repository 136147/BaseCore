using BaseCore.DBCore.ViewModel;
using BaseCore.Redis;
using Furion.FriendlyException;
using Mapster;
using System;
using System.Collections.Generic;
using System.Text;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain
{

	/// <summary>
	/// 角色权限服务
	/// </summary>
	public class SysRolePermissionService(UserCacheService UserCacheService) : BaseMstServiceT<SysRolePermission, SysRolePermissionListSaveDto<SysRolePermissionSaveDto>, SysRolePermissionSaveDto, SysRolePermissionOutDto, SysRolePermissionSearchDto>
		, ISysRolePermissionService
	{
        public async Task<List<SysRolePermissionOutDto>?> GetListByRoleIds(List<decimal> roleIds)
        {
            if (roleIds == null || roleIds.Count == 0)
            {
                return new List<SysRolePermissionOutDto>();
            }

            var result = new List<SysRolePermissionOutDto>();

            foreach (var batch in GetBatch(roleIds))
            {
                // 必须 Includes(SysMenu)：SysRolePermission.PermissionCode 是
                // `this.SysMenu?.PermissionCode` 的计算属性，不加载导航时恒为 null，
                // 登录下发的权限码就会全空（接口级授权恒 403）。
                var datas = await Db.Queryable<SysRolePermission>()
                    .Includes(x => x.SysMenu)
                    .NotDel()
                    .WithTenant()
                    .Where(x => batch.Contains(x.MstId))
                    .ToListAsync();

                if (datas.Count > 0)
                {
                    result.AddRange(datas.Adapt<List<SysRolePermissionOutDto>>());
                }
            }

            return result;
        }

        public override async Task<bool> SaveMst(SysRolePermissionListSaveDto<SysRolePermissionSaveDto> data)
        {
            await base.SaveMst(data);

            // 查出最新，并存到缓存里
            await SaveCacheData(data.MstId);

            return true;
        }

        public async Task<List<decimal>> GetRolePermissions(List<decimal> roleIds)
        {
            var result = new List<decimal>();

            // 检查缓存
            var cacheDatas = await UserCacheService.GetRolePermisionCache<List<SysRolePermissionOutDto>>(UserContextService.TenantId, UserContextService.UserId);
            if (cacheDatas != null)
            {
                return cacheDatas.Select(x => x.MenuId).ToList();
            }

            result = await Db.Queryable<SysRolePermission>()
                .Where(x => roleIds.Contains(x.MstId))
                .NotDel()
                .Select(x => x.MenuId)
                .ToListAsync();

            return result;
        }

        /// <summary>
        /// 角色授权弹窗的数据：启用中的租户菜单树（含按钮）+ 该角色已勾选的菜单主键
        /// </summary>
        /// <remarks>
        /// <para>
        /// 与登录下发权限的查询口径保持一致（<c>NotDel().WithTenant()</c>），
        /// 这样弹窗里看到的勾选状态就是登录真正会拿到的授权，不会出现“界面已勾、登录没有”。
        /// 菜单本身是全局数据（DBInit 种下的 SYS_MENU 不分租户），这里按“全局 + 当前租户”取。
        /// </para>
        /// <para>
        /// 只列「启用」的节点（含祖先停用的整棵子树）：停用在登录侧等于“不授予权限码”，
        /// 列出来也勾不出真实授权。<c>IsVisible=false</c> 的隐藏按钮不过滤——它只表示“界面上没有入口”，
        /// 授权与接口调用照常，正是敏感接口需要的形态。
        /// </para>
        /// </remarks>
        public async Task<RoleAuthorizeOut> GetRoleAuthorizeAsync(decimal roleId)
        {
            await EnsureCanAuthorizeAsync();

            var role = await GetAuthorizeRoleAsync(roleId);

            var menus = await DbNow.Queryable<SysMenu>()
                .NotDel()
                .WithTenantOrGlobal()
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            // 授权树只列「启用」的节点：停用节点（含祖先停用的整棵子树）登录后根本不授予权限码
            // （GetPermissionCodesByIds 只看 IsEnabled），放进弹窗只会勾出「界面已勾、登录没有」的假授权。
            // 「可见」不参与过滤：隐藏按钮（IsVisible=false）照样要在授权树里勾得到，它只是界面上没有入口。
            var disabledIds = ResolveDisabledSubtreeIds(menus.Select(x => (x.Id, x.MstId, x.IsEnabled)));

            var granted = await Db.Queryable<SysRolePermission>()
                .NotDel()
                .WithTenant()
                .Where(x => x.MstId == role.Id)
                .Select(x => x.MenuId)
                .ToListAsync();

            var flat = menus
                .Where(x => !disabledIds.Contains(x.Id))
                .Select(x => new RoleAuthorizeMenuOut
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
                // SysRole 没有 Description 字段，这里回填角色类型的可读文案给弹窗做副标题
                RoleDescription = (int)role.RoleType == 0 ? "租户角色" : "平台角色",
                // 只有超级管理员角色是“系统控制、不可改”，其余内置角色（访客等）都允许在界面调整
                IsBuiltIn = role.IsSuperAdmin,
                MenuIds = granted,
                Menus = BuildAuthorizeTree(flat, 0)
            };
        }

        /// <summary>
        /// 保存角色授权：按“勾选结果全量覆盖”做增/删差集，单事务提交
        /// </summary>
        /// <remarks>
        /// 语义是全量覆盖（没勾的都回收），所以这里不能复用 <c>SaveMst</c>：
        /// ① SaveMst 需要前端带 Id，授权弹窗只有菜单主键，没有授权行主键；
        /// ② SaveMst 的删除分支只有在“有修改行”时才会执行（<c>dbDatas.Any() &amp;&amp; upds.Any()</c>），
        /// 纯取消勾选的场景一条都删不掉，权限回收会静默失效。
        /// 删除走软删（与 <c>DelByMstId</c> 一致），SYS_ROLE_PERMISSION 上没有 (TenantId,MstId,MenuId) 唯一索引，
        /// 回收后重新勾选会插入新行，不会再撞唯一约束。
        /// </remarks>
        public async Task<bool> SaveRoleAuthorizeAsync(RoleAuthorizeSaveDto data)
        {
            await EnsureCanAuthorizeAsync();

            if (data is null || data.RoleId <= 0)
            {
                throw Oops.Err(400, "请选择要授权的角色");
            }

            var role = await GetAuthorizeRoleAsync(data.RoleId);

            // 内置角色（IsSys）现在允许改权限：审计员、运营人员、访客这类角色恰恰需要平台/租户按需调整。
            // 只有「超级管理员角色」仍然禁止——它的权限是“全部菜单”，由系统保证，改小了会把自己锁死。
            if (role.IsSuperAdmin)
            {
                throw Oops.Err(400, "超级管理员角色拥有全部权限，不允许在界面修改");
            }

            var tenantId = UserContextService.TenantId;
            var userId = UserContextService.UserId;

            // 只接受真实存在、且「启用」的菜单，避免前端旧缓存里的已删/停用菜单被写进来。
            // 停用节点不授予权限码（GetPermissionCodesByIds 只看 IsEnabled），写进来只会变成脏授权。
            var wanted = (data.MenuIds ?? new List<decimal>()).Where(x => x > 0).Distinct().ToList();
            var allMenus = await DbNow.Queryable<SysMenu>()
                .NotDel()
                .WithTenantOrGlobal()
                .Select(x => new { x.Id, x.MstId, x.IsEnabled })
                .ToListAsync();
            var disabledIds = ResolveDisabledSubtreeIds(allMenus.Select(x => (x.Id, x.MstId, x.IsEnabled)));
            var enabledMenuIds = allMenus.Select(x => x.Id).Where(x => !disabledIds.Contains(x)).ToHashSet();

            var validMenuIds = wanted.Where(enabledMenuIds.Contains).ToList();

            var existing = await Db.Queryable<SysRolePermission>()
                .NotDel()
                .WithTenant()
                .Where(x => x.MstId == role.Id)
                .ToListAsync();

            var existingMenuIds = existing.Select(x => x.MenuId).ToHashSet();
            var toAdd = validMenuIds.Where(x => !existingMenuIds.Contains(x)).ToList();
            // 差集只在「授权树里出现过的菜单」范围内做：停用节点的既有授权要原样保留，
            // 否则任何人保存一次该角色，停用按钮的授权就被静默回收，重新启用后权限也不会回来。
            var toDelIds = existing
                .Where(x => enabledMenuIds.Contains(x.MenuId) && !validMenuIds.Contains(x.MenuId))
                .Select(x => x.Id)
                .ToList();

            if (toAdd.Count == 0 && toDelIds.Count == 0)
            {
                // 授权没有任何变化：不写库，但缓存仍然刷新一次（可能已被别的路径改脏）
                await SaveCacheData(role.Id);
                return true;
            }

            DbNow.Ado.BeginTran();
            try
            {
                if (toDelIds.Count > 0)
                {
                    await DbNow.Updateable<SysRolePermission>()
                        .SetColumns(x => new SysRolePermission { IsDeleted = true, UpdatedId = userId })
                        .Where(x => toDelIds.Contains(x.Id))
                        .ExecuteCommandAsync();
                }

                if (toAdd.Count > 0)
                {
                    var rows = toAdd.Select(menuId => new SysRolePermission
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = role.Id,
                        MenuId = menuId,
                        TenantId = string.IsNullOrWhiteSpace(tenantId) ? null : tenantId,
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

            // 与 SaveMst 一致：把最新授权写进当前账号的角色权限缓存
            await SaveCacheData(role.Id);

            return true;
        }

        /// <summary>
        /// 取可授权的角色：必须在“当前租户 + 内置全局角色”范围内
        /// </summary>
        private async Task<SysRole> GetAuthorizeRoleAsync(decimal roleId)
        {
            var role = await DbNow.Queryable<SysRole>()
                .NotDel()
                .WithTenantOrGlobal()
                .Where(x => x.Id == roleId)
                .FirstAsync();

            if (role is null)
            {
                throw Oops.Err(404, "角色不存在，或不在当前租户范围内");
            }

            return role;
        }

        /// <summary>
        /// 维护角色授权只对管理员开放：平台身份，或角色里带 <c>IsSuperAdmin</c> 的租户管理员
        /// </summary>
        /// <remarks>
        /// 动作名 <c>AuthorizeMenus / SaveAuthorizeMenus</c> 不在 <c>JwtHandler.BuildPermissionCode</c>
        /// 的映射表里，所以接口级权限码校验不覆盖它们（登录即可访问），必须在这里显式判身份，
        /// 否则任意登录账号都能给自己所属角色扩权。
        /// </remarks>
        private async Task EnsureCanAuthorizeAsync()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return;
            }

            var userId = UserContextService.UserId;
            if (userId <= 0)
            {
                throw Oops.Err(401, "登录信息已失效，请重新登录");
            }

            var roleIds = await DbNow.Queryable<SysRoleUser>()
                .NotDel()
                .Where(x => x.UserId == userId)
                .Select(x => x.RoleId)
                .ToListAsync();

            if (roleIds.Count > 0
                && await DbNow.Queryable<SysRole>().NotDel().Where(x => roleIds.Contains(x.Id) && x.IsSuperAdmin).AnyAsync())
            {
                return;
            }

            throw Oops.Err(403, "只有平台管理员或租户管理员可以维护角色授权");
        }

        /// <summary>
        /// 停用节点及其全部下级的 Id 集合（停用父页签 = 整棵子树不再授予权限码）。
        /// </summary>
        /// <remarks>
        /// 与 <c>SysMenuService.GetDisabledSubtreeIdsAsync</c> / <c>ButtonVisibilityFilter</c> 同一口径：
        /// 停用是「子树失效」，只判按钮自己的 <c>IsEnabled</c> 会留下“勾得上、登录没有”的假勾选。
        /// </remarks>
        private static HashSet<decimal> ResolveDisabledSubtreeIds(IEnumerable<(decimal Id, decimal MstId, bool IsEnabled)> nodes)
        {
            var rows = nodes.ToList();
            var disabled = rows.Where(x => !x.IsEnabled).Select(x => x.Id).ToHashSet();
            if (disabled.Count == 0)
            {
                return disabled;
            }

            var children = rows.GroupBy(x => x.MstId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            var queue = new Queue<decimal>(disabled);
            while (queue.Count > 0)
            {
                if (!children.TryGetValue(queue.Dequeue(), out var ids))
                {
                    continue;
                }

                foreach (var id in ids)
                {
                    if (disabled.Add(id))
                    {
                        queue.Enqueue(id);
                    }
                }
            }

            return disabled;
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

        private async Task<bool> SaveCacheData(decimal mstId)
        {
            var latestData = await GetByMstId(mstId);
            if (latestData != null)
            {
                await UserCacheService.SetRolePermisionCache(UserContextService.TenantId, UserContextService.UserId, latestData);
            }

            return true;
        }


    }
    public interface ISysRolePermissionService : IBaseMstServiceT<SysRolePermission, SysRolePermissionListSaveDto<SysRolePermissionSaveDto>, SysRolePermissionSaveDto, SysRolePermissionOutDto, SysRolePermissionSearchDto>
    {
        Task<List<SysRolePermissionOutDto>?> GetListByRoleIds(List<decimal> roleIds);
        Task<List<decimal>> GetRolePermissions(List<decimal> roleIds);

        /// <summary>
        /// 角色授权弹窗数据（全量菜单树 + 已勾选菜单）
        /// </summary>
        Task<RoleAuthorizeOut> GetRoleAuthorizeAsync(decimal roleId);

        /// <summary>
        /// 保存角色授权（全量覆盖）
        /// </summary>
        Task<bool> SaveRoleAuthorizeAsync(RoleAuthorizeSaveDto data);
    }

}
