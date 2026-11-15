using BaseCore.DBCore.Method;
using Furion.FriendlyException;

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
        /// <summary>
        /// 平台侧界面上不画入口的按钮权限码（超级管理员的按钮显隐不看权限码，靠这份黑名单压掉）。
        /// </summary>
        /// <remarks>
        /// 两个开关都收进来，因为界面结论一样：<c>IsVisible=false</c> = 不显示入口；
        /// <c>IsEnabled=false</c>（或祖先停用）= 功能关掉，入口更不该出现。
        /// 接口层面只有「停用」会拒绝调用（见 <c>ButtonVisibilityFilter</c>），「可见」不影响授权。
        /// </remarks>
        public async Task<List<string>> GetHiddenPermissionCodesAsync()
        {
            var rows = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Where(x => x.Type == SysMenuEnum.Button)
                .Select(x => new { x.Id, x.PermissionCode, x.IsVisible, x.IsEnabled })
                .ToListAsync();

            // 停用的父菜单会让整棵子树失效，所以黑名单不能只看按钮自己的开关
            var disabledIds = await GetDisabledSubtreeIdsAsync();

            return rows.Where(x => !x.IsVisible || !x.IsEnabled || disabledIds.Contains(x.Id))
                .Select(x => x.PermissionCode?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// 停用节点及其全部下级的 Id 集合（停用父节点 = 整棵子树不再下发菜单、不再授予权限码）。
        /// </summary>
        private async Task<HashSet<decimal>> GetDisabledSubtreeIdsAsync()
        {
            var rows = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Select(x => new { x.Id, x.MstId, x.IsEnabled })
                .ToListAsync();

            var children = rows.GroupBy(x => x.MstId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            var disabled = new HashSet<decimal>(rows.Where(x => !x.IsEnabled).Select(x => x.Id));
            var queue = new Queue<decimal>(disabled);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!children.TryGetValue(current, out var kids))
                {
                    continue;
                }

                foreach (var kid in kids)
                {
                    if (disabled.Add(kid))
                    {
                        queue.Enqueue(kid);
                    }
                }
            }

            return disabled;
        }

        /// <summary>
        /// 启用/停用平台菜单（停用连带整棵子树失效），并发送 <c>plat_menu:setstatus</c> 动作消息。
        /// </summary>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var menu = await Db.Queryable<PlatMenu>().NotDel().Where(x => x.Id == id).FirstAsync();
            if (menu is null)
            {
                throw Oops.Err(404, "菜单不存在，或已被删除");
            }

            var rows = await Db.Updateable<PlatMenu>()
                .SetColumns(x => x.IsEnabled == enabled)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .SetColumns(x => x.UpdatedId == UserContextService.UserId)
                .Where(x => x.Id == id && !x.IsDeleted)
                .ExecuteCommandAsync();

            if (rows <= 0)
            {
                return false;
            }

            menu.IsEnabled = enabled;
            await NotifyMessageActionAsync("setstatus", menu.Id, menu);

            return true;
        }

        public async Task<List<MenuTreeOut>> GetMyMenusAsync()
        {
            var (_, isSuperAdmin) = await PlatRoleUserService.GetRolesByUserId(HttpContextHelper.UserId);

            var menus = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Where(x => x.IsVisible)
                // 停用的节点（含其下级）不再出现在导航里
                .Where(x => x.IsEnabled)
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

            // 查询类按钮固定不记录操作日志（与系统菜单同一规则，见 MenuLogRules）：
            // 开关只是显示，保存时按权限码动作纠正，避免「勾了却没日志」的状态漂移。
            if (data.Type == SysMenuEnum.Button && MenuLogRules.IsQueryPermission(data.PermissionCode))
            {
                data.IsLogOperation = false;
            }

            return exists ? null : $"所属应用 {data.AppCode} 不存在或已禁用，请先到「应用配置」里添加！";
        }

        /// <summary>
        /// 修改菜单后单独补写「是否可见」「记录操作日志」「切换时刷新界面」「打开方式」「所属应用」五列。
        /// 基类 UpdAsync 是补丁语义（默认值列、空值列都不写库），
        /// 所以 false 值的开关、改回「页签打开」(0) 的打开方式、清空的所属应用都提交不上去；
        /// 编辑表单每次都会带完整值，这里按提交值显式写一次。
        /// </summary>
        /// <remarks>
        /// IsVisible 是 bool 且默认 false：不在这里显式补写，把菜单改成「禁用（不可见）」永远存不进去
        /// （表现为保存后再次打开编辑/列表仍显示「启用」）。
        /// IsLogOperation 默认 true，关掉时提交 false，同样属于「默认值不写库」，必须显式补写。
        /// </remarks>
        public override async Task<bool> UpdAsync(PlatMenuSaveDto data)
        {
            var result = await base.UpdAsync(data);

            if (data.Id > 0)
            {
                await DbNow.Updateable<PlatMenu>()
                    .SetColumns(x => x.IsVisible == data.IsVisible)
                    .SetColumns(x => x.IsLogOperation == data.IsLogOperation)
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

        /// <summary>
        /// 平台侧被「是否可见」关掉的按钮权限码（超级管理员的按钮黑名单）
        /// </summary>
        Task<List<string>> GetHiddenPermissionCodesAsync();

        /// <summary>
        /// 启用/停用平台菜单（停用连带整棵子树失效）
        /// </summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);
    }
}
