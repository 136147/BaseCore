namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 平台菜单服务
    /// </summary>
    public class PlatMenuService(IPlatRoleUserService PlatRoleUserService) : BaseServiceT<PlatMenu, PlatMenuSaveDto, PlatMenuOutDto, PlatMenuSearchDto>, IPlatMenuService, ITransient
    {
        /// <summary>
        /// 获取菜单树（平台管理员维护用，返回全部可见节点，不按身份过滤）
        /// </summary>
        public async Task<List<PlatMenuOutDto>> GetTreeAsync()
        {
            var all = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Where(x => x.IsVisible)
                .OrderBy(x => x.OrderNo)
                .Select(x => new PlatMenuOutDto { Id = x.Id }, true)
                .ToListAsync();
            return all;
        }

        /// <summary>
        /// 获取当前登录平台用户可见的导航树
        /// </summary>
        /// <remarks>
        /// 平台侧与租户侧规则对称：平台超管（PlatRole.IsSuperAdmin）取全部菜单，
        /// 其他平台角色只取 Token 里的 PlatformMenuIds，并补齐祖先节点；
        /// 只返回 Type = 菜单/页签 且 IsVisible 的节点，按钮不参与导航。
        /// </remarks>
        public async Task<List<MenuTreeOut>> GetMyMenusAsync()
        {
            var (_, isSuperAdmin) = await PlatRoleUserService.GetRolesByUserId(HttpContextHelper.UserId);

            var menus = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Where(x => x.IsVisible)
                .Where(x => x.Type == SysMenuEnum.Menu || x.Type == SysMenuEnum.Tab)
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            if (!isSuperAdmin)
            {
                var granted = HttpContextHelper.PlatformMenuIds;
                var nodeMap = menus.ToDictionary(x => x.Id);
                var keep = new HashSet<decimal>();

                foreach (var menuId in granted)
                {
                    var current = menuId;
                    // 沿 MstId 向上补齐祖先节点；guard 按节点总数收敛，天然防环
                    for (var guard = 0; guard <= nodeMap.Count; guard++)
                    {
                        if (current <= 0 || !nodeMap.TryGetValue(current, out var node))
                        {
                            break;
                        }

                        if (!keep.Add(current))
                        {
                            break;
                        }

                        current = node.MstId;
                    }
                }

                menus = menus.Where(x => keep.Contains(x.Id)).ToList();
            }

            // 所属应用：平台菜单同样可以指向内部/外部前端，拼「打开地址」时前端需要应用地址
            var apps = (await DbNow.Queryable<SysApp>().NotDel().Where(x => x.IsEnabled).ToListAsync())
                .Where(x => !string.IsNullOrWhiteSpace(x.Code))
                .GroupBy(x => x.Code!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            return BuildMenuTree(menus, 0, apps);
        }

        /// <summary>
        /// 新增平台菜单前：所属应用必须是当前作用域下启用中的应用（留空 = 当前前端界面）
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(PlatMenuSaveDto data)
        {
            var error = await NormalizeAppCodeAsync(data);
            return error is null ? (true, string.Empty) : (false, error);
        }

        /// <summary>
        /// 修改平台菜单前：补回没传的编码/名称/父级（补丁语义），并校验所属应用
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatMenuSaveDto data)
        {
            var existing = await DbNow.Queryable<PlatMenu>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (existing is null)
            {
                return (false, "菜单不存在或已删除！");
            }

            data.Code = string.IsNullOrWhiteSpace(data.Code) ? existing.Code : data.Code.Trim();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? existing.Name : data.Name;
            data.MstId = data.MstId > 0 ? data.MstId : existing.MstId;

            if (data.MstId == data.Id)
            {
                return (false, "不能把菜单挂到自己下面！");
            }

            var error = await NormalizeAppCodeAsync(data);
            return error is null ? (true, string.Empty) : (false, error);
        }

        /// <summary>
        /// 所属应用规范化 + 存在性校验（空编码统一成 null；编码统一小写，与 SYS_APP.Code 约定一致）
        /// </summary>
        private async Task<string?> NormalizeAppCodeAsync(PlatMenuSaveDto data)
        {
            data.AppCode = string.IsNullOrWhiteSpace(data.AppCode) ? null : data.AppCode!.Trim().ToLowerInvariant();
            if (data.AppCode is null)
            {
                return null;
            }

            var exists = await DbNow.Queryable<SysApp>()
                .NotDel()
                .Where(x => x.IsEnabled)
                .AnyAsync(x => x.Code == data.AppCode);

            return exists ? null : $"所属应用 {data.AppCode} 不存在或已禁用，请先到「应用配置」里添加！";
        }

        /// <summary>
        /// 修改菜单后单独补写「切换时刷新界面」「打开方式」「所属应用」三列。
        /// 基类 UpdAsync 是补丁语义（默认值列、空值列都不写库），
        /// 所以 false 值的开关、改回「页签打开」(0) 的打开方式、清空的所属应用都提交不上去；
        /// 编辑表单每次都会带完整值，这里按提交值显式写一次。
        /// </summary>
        public override async Task<bool> UpdAsync(PlatMenuSaveDto data)
        {
            var result = await base.UpdAsync(data);

            if (data.Id > 0)
            {
                await DbNow.Updateable<PlatMenu>()
                    .SetColumns(x => x.IsRefreshOnSwitch == data.IsRefreshOnSwitch)
                    .SetColumns(x => x.OpenMode == data.OpenMode)
                    .SetColumns(x => x.AppCode == data.AppCode)
                    .Where(x => x.Id == data.Id)
                    .ExecuteCommandAsync();
            }

            return result;
        }

        /// <summary>
        /// 把扁平平台菜单列表组织成树（按 MstId 递归归组，子节点按 OrderNo 排序）
        /// </summary>
        /// <param name="menus">同一身份的可见菜单全量</param>
        /// <param name="parentId">父级主键</param>
        /// <param name="apps">应用配置字典（Code → 应用），可为空</param>
        /// <returns></returns>
        private static List<MenuTreeOut> BuildMenuTree(List<PlatMenu> menus, decimal parentId, Dictionary<string, SysApp>? apps = null)
        {
            return menus
                .Where(x => x.MstId == parentId)
                .OrderBy(x => x.OrderNo)
                .ThenBy(x => x.Id)
                .Select(x => new MenuTreeOut
                {
                    Id = x.Id,
                    MstId = x.MstId,
                    Code = x.Code,
                    Name = x.Name,
                    Path = x.Path,
                    Icon = x.Icon,
                    Type = (int)x.Type,
                    PermissionCode = x.PermissionCode,
                    OrderNo = x.OrderNo,
                    IsVisible = x.IsVisible,
                    IsRefreshOnSwitch = x.IsRefreshOnSwitch,
                    AppCode = x.AppCode,
                    AppType = AppOf(x.AppCode, apps) is { } app ? (int)app.AppType : null,
                    AppUrl = AppOf(x.AppCode, apps)?.Url,
                    OpenMode = (int)x.OpenMode,
                    Children = BuildMenuTree(menus, x.Id, apps)
                })
                .ToList();
        }

        /// <summary>
        /// 按编码取应用配置（空编码/找不到都返回 null = 当前前端界面）
        /// </summary>
        private static SysApp? AppOf(string? appCode, Dictionary<string, SysApp>? apps)
        {
            if (string.IsNullOrWhiteSpace(appCode) || apps is null)
            {
                return null;
            }

            return apps.TryGetValue(appCode, out var app) ? app : null;
        }
    }

    public interface IPlatMenuService : IBaseServiceT<PlatMenu, PlatMenuSaveDto, PlatMenuOutDto, PlatMenuSearchDto>
    {
        /// <summary>
        /// 获取菜单树（维护用）
        /// </summary>
        Task<List<PlatMenuOutDto>> GetTreeAsync();

        /// <summary>
        /// 获取当前登录平台用户可见的导航树
        /// </summary>
        Task<List<MenuTreeOut>> GetMyMenusAsync();
    }
}
