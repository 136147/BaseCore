using BaseCore.DBCore.Method;
using BaseCore.DBCore.ViewModel;
using BaseCore.Redis;
using Furion.DatabaseAccessor;
using Furion.FriendlyException;
using Furion.JsonSerialization;
using Furion.LinqBuilder;
using LogHelper;
using Microsoft.CodeAnalysis;
using NetTaste;
using System.Text.Json;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// SysMenu服务服务
    /// </summary>
    public class SysMenuService(ISysMenuConfigService SysMenuConfigService,
        UserCacheService MenuCacheService,
        ISysRoleUserService SysRoleUserService,
        ISysMenuConfigUserService SysMenuConfigUserService) : BaseMstServiceT<SysMenu, SysMenuListSaveDto<SysMenuSaveDto>, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>
        , ISysMenuService
    {

        /// <summary>
        /// 获取菜单配置的授权码信息
        /// </summary>
        /// <param name="menuIds"></param>
        /// <returns></returns> 
        public async Task<List<string>> GetPermissionCodesByIds(List<decimal> menuIds)
        {
            var result = new List<string>();

            if (menuIds == null || menuIds.Count == 0)
            {
                return result;
            }

            // 权限码约定挂在“按钮”类型菜单上，目录/页签类型没有 PermissionCode
            var batchIds = GetBatch(menuIds);
            // 停用节点连同其下级一起失效（停用父页签 = 整棵子树不再授权）
            var disabledIds = await GetDisabledSubtreeIdsAsync();
            foreach (var item in batchIds)
            {
                // 原实现查出了 apiMenus 却从未写入 result，方法恒返回空列表；
                // 而接口级授权比对的正是这串权限码，等于授权永远不成立。
                var codes = await Db.Queryable<SysMenu>()
                    .NotDel()
                    .Where(x => x.Type == SysMenuEnum.Button && item.Contains(x.Id))
                    // 「是否可见」只管界面显示（前端按 HiddenPermissionCodes 不渲染入口），不影响授权与接口；
                    // 功能开关是「是否启用」：停用节点（含祖先停用）才不再授予权限码。
                    .Where(x => x.IsEnabled)
                    .Select(x => new { x.Id, x.PermissionCode })
                    .ToListAsync();

                result.AddRange(codes
                    .Where(x => !disabledIds.Contains(x.Id) && !string.IsNullOrWhiteSpace(x.PermissionCode))
                    .Select(x => x.PermissionCode!));
            }

            return result.Distinct().ToList();
        }

        /// <summary>
        /// 当前租户界面上要隐藏入口的按钮权限码（只影响界面渲染，不参与接口授权）
        /// </summary>
        /// <remarks>
        /// 两个开关分工：<c>IsEnabled</c> 是功能开关（停用 = 不下发导航、不授予权限码、接口 403）；
        /// <c>IsVisible</c> 只是界面显示开关（关掉 = 界面上不渲染这个按钮，但授权与接口照常）。
        /// 这里把两种都收进来，因为对前端来说结论一样：不要画这个入口。
        /// 超级管理员的按钮显隐是「直接放行」的（不看 <see cref="GetPermissionCodesByIds"/> 的结果），
        /// 所以必须靠这份黑名单才能把隐藏的入口压下去。目录/页签没有权限码，这里只取按钮。
        /// </remarks>
        public async Task<List<string>> GetHiddenPermissionCodesAsync()
        {
            var rows = await Db.Queryable<SysMenu>()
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
            var rows = await Db.Queryable<SysMenu>()
                .NotDel()
                .Select(x => new { x.Id, x.MstId, x.IsEnabled })
                .ToListAsync();

            var children = rows.GroupBy(x => x.MstId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            var disabled = new HashSet<decimal>(rows.Where(x => !x.IsEnabled).Select(x => x.Id));
            var queue = new Queue<decimal>(disabled);

            // 广度优先把「停用节点」的全部后代拉进来（guard 靠集合本身收敛，天然防环）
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
        /// 启用/停用菜单（停用连带整棵子树失效；恢复时只需启用该节点本身，下级各自的开关保持原样）。
        /// </summary>
        /// <remarks>
        /// 状态变更不是框架的 Add/Upd/Del，走不到基类的消息通知钩子，
        /// 所以这里显式调 <see cref="BaseServiceT{T, TSave, TOut, TSearch}.NotifyMessageActionAsync"/>
        /// 发 <c>sys_menu:setstatus</c> 动作，消息模板绑上它就能监听菜单启停（与定时任务启停同一模式）。
        /// </remarks>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var menu = await Db.Queryable<SysMenu>().NotDel().Where(x => x.Id == id).FirstAsync();
            if (menu is null)
            {
                throw Oops.Err(404, "菜单不存在，或已被删除");
            }

            var rows = await Db.Updateable<SysMenu>()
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

        /// <summary>
        /// 新增菜单前：编码/名称必填、编码唯一、父级必须存在；
        /// 按钮类型自动补权限码（约定 {页面编码}:{动作}，界面只填动作时也能用）。
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysMenuSaveDto data)
        {
            var error = await NormalizeAsync(data, isAdd: true);
            return error is null ? (true, string.Empty) : (false, error);
        }

        /// <summary>
        /// 修改菜单前：禁止把菜单挂到自己或自己的下级；改编码时校验唯一性。
        /// 框架的 Upd 是“补丁语义”（只写本次非空列），所以这里先把没传的 Code/Name/MstId 用库里的值补回来，
        /// 否则前端只改个名称就会把编码清空、把菜单悄悄挪到根节点。
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysMenuSaveDto data)
        {
            var existing = await Db.Queryable<SysMenu>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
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

            if (data.MstId > 0)
            {
                var descendants = await GetDescendantIdsAsync(data.Id);
                if (descendants.Contains(data.MstId))
                {
                    return (false, "不能把菜单挂到自己的下级菜单下面！");
                }
            }

            var error = await NormalizeAsync(data, isAdd: false, existing: existing);
            return error is null ? (true, string.Empty) : (false, error);
        }

        /// <summary>
        /// 删除菜单前：有子菜单不允许删除（否则孩子变成孤儿节点，界面导航直接丢掉一块）
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var hasChildren = await Db.Queryable<SysMenu>().NotDel().AnyAsync(x => ids.Contains(x.MstId));
            return hasChildren ? (false, "该菜单下还有子菜单，请先删除子菜单！") : (true, string.Empty);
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
        /// IsLogOperation 默认 true，关掉时提交的是 false，同样属于「默认值不写库」，必须显式补写。
        /// </remarks>
        public override async Task<bool> UpdAsync(SysMenuSaveDto data)
        {
            var result = await base.UpdAsync(data);

            if (data.Id > 0)
            {
                await Db.Updateable<SysMenu>()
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
        /// 菜单字段规范化 + 校验
        /// </summary>
        private async Task<string?> NormalizeAsync(SysMenuSaveDto data, bool isAdd, SysMenu? existing = null)
        {
            data.Code = data.Code?.Trim();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return "菜单编码不能为空！";
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                return "菜单名称不能为空！";
            }

            if (data.MstId < 0)
            {
                data.MstId = 0;
            }

            if (data.MstId > 0)
            {
                var parentExists = await Db.Queryable<SysMenu>().NotDel().AnyAsync(x => x.Id == data.MstId);
                if (!parentExists)
                {
                    return "上级菜单不存在！";
                }
            }

            var duplicated = isAdd
                ? await Db.Queryable<SysMenu>().NotDel().AnyAsync(x => x.Code == data.Code)
                : await Db.Queryable<SysMenu>().NotDel().AnyAsync(x => x.Id != data.Id && x.Code == data.Code);

            if (duplicated)
            {
                return $"菜单编码 {data.Code} 已存在！";
            }

            // 所属应用：留空 = 当前前端界面；填了就必须是当前租户下启用中的应用。
            // 保存期就校验（而不是等打开页面才 404），避免菜单里长期挂着一条打不开的悬空引用。
            data.AppCode = string.IsNullOrWhiteSpace(data.AppCode) ? null : data.AppCode!.Trim().ToLowerInvariant();
            if (data.AppCode is not null)
            {
                var appExists = await Db.Queryable<SysApp>().NotDel().Where(x => x.IsEnabled).AnyAsync(x => x.Code == data.AppCode);
                if (!appExists)
                {
                    return $"所属应用 {data.AppCode} 不存在或已禁用，请先到「应用配置」里添加！";
                }
            }

            // 目录与页签不应该带权限码（权限码只挂在按钮上，与 GetPermissionCodesByIds 的约定一致）；
            // 修改时只有“类型真的变了”才动权限码，避免补丁更新把按钮的权限码抹掉。
            if (data.Type != SysMenuEnum.Button)
            {
                if (existing is null || existing.Type != data.Type)
                {
                    data.PermissionCode = null;
                }

                return null;
            }

            if (string.IsNullOrWhiteSpace(data.PermissionCode))
            {
                data.PermissionCode = existing?.PermissionCode;
            }

            if (string.IsNullOrWhiteSpace(data.PermissionCode))
            {
                data.PermissionCode = data.Code!.Contains(':') ? data.Code : $"{data.Code}:list";
            }

            // 查询类按钮固定不记录操作日志（项目规则，见 MenuLogRules）：界面上那个开关只是显示，
            // 保存时一律按权限码动作纠正，避免出现「勾了却没日志」的状态漂移。
            if (MenuLogRules.IsQueryPermission(data.PermissionCode))
            {
                data.IsLogOperation = false;
            }

            return null;
        }

        /// <summary>
        /// 取某菜单的全部后代 Id
        /// </summary>
        private async Task<List<decimal>> GetDescendantIdsAsync(decimal id)
        {
            var all = await Db.Queryable<SysMenu>().NotDel().Select(x => new { x.Id, x.MstId }).ToListAsync();
            var result = new List<decimal>();
            var queue = new Queue<decimal>();
            queue.Enqueue(id);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var item in all.Where(x => x.MstId == current))
                {
                    if (result.Contains(item.Id))
                    {
                        continue;
                    }

                    result.Add(item.Id);
                    queue.Enqueue(item.Id);
                }
            }

            return result;
        }

        /// <summary>
        /// 根据JSON转换成对象，只对第一层数据转换，子对象不转换
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<JsonMenuRepDto> JsonToObj(JsonMenuReqDto data)
        {
            var result = new JsonMenuRepDto();
            if (data == null || data.JsonObj == null)
            {
                return result;
            }
            try
            {
                try
                {
                    // 检查对象是否是内部接口返回的对象，ApiRepData<Object>
                    var recObj = await ConvertEx.ConvertToAsync<ApiRepData<PagedRes<object>>>(data.JsonObj);
                    if (recObj == null)
                    {
                        // 解析 PagedRes<object>
                        var recObjPage = await ConvertEx.ConvertToAsync<PagedRes<object>>(data.JsonObj);

                        if (recObjPage == null)
                        {
                            // 非内部接口返回的对象，按第一层Object处理
                            var iObj = await ConvertEx.ConvertToAsync<object>(data.JsonObj);
                            if (iObj == null)
                            {
                                throw Oops.Oh($"解析失败");
                            }
                            result.FieldInfos = await ConvertEx.GetRetFieldInfos(iObj);
                        }
                        else
                        {
                            if (!recObjPage.Datas.Any())
                            {
                                throw Oops.Oh($"解析失败");
                            }
                            else
                            {
                                result.FieldInfos = await ConvertEx.GetRetFieldInfos(recObjPage.Datas.First());
                            }
                        }
                    }
                    else
                    {

                        // 解析 obj.Data
                        if (recObj.Data == null)
                        {
                            throw Oops.Oh($"解析失败");
                        }

                        if (recObj.Data.Datas != null && recObj.Data.Datas.Any())
                        {
                            result.FieldInfos = await ConvertEx.GetRetFieldInfos(recObj.Data.Datas.First());
                        }
                    }
                }
                catch (Exception)
                {
                    // 非内部接口返回的对象，按第一层Object处理
                    result.FieldInfos = await ConvertEx.GetRetFieldInfos(data.JsonObj);
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex);
                throw Oops.Oh($"解析失败");
            }
            

            return result;
        }

        /// <summary>
        /// 获取所有的自定义类型
        /// </summary>
        /// <returns></returns>
        public async Task<List<MenuFieldTypeDto>> GetAllTypes()
        {
            var result = MenuFieldType.GetAllTypes();

            return await Task.FromResult(result);
        }

        #region 用户-菜单项

        /// <summary>
        /// 用户-菜单配置项
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
        {
            await SysMenuConfigUserService.SaveMst(data);

            // 查询改用户-菜单配置项数据
            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, data.MstId);
            if (menuConfigIds.Any())
            {
                var saveCache = await SysMenuConfigService.GetListByIdsAsync(menuConfigIds);
                if (saveCache != null)
                {
                    await MenuCacheService.SetUserMenuCache(UserContextService.TenantId, UserContextService.UserId.ToString(), saveCache);
                }
            }

            return true;
        }

        /// <summary>
        /// 获取某个用户的菜单配置项
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(decimal menuId)
        {
            var result = new List<SysMenuConfigOutDto>();

            // 有缓存，优先返回缓存的
            result = await MenuCacheService.GetUserMenuCache<List<SysMenuConfigOutDto>>(UserContextService.TenantId, UserContextService.UserId.ToString());
            if (result != null)
            {
                return result;
            }

            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, menuId);
            if (menuConfigIds.Any())
            {
                result = await SysMenuConfigService.GetListByIdsAsync(menuConfigIds);
            }
            else
            {
                result = await GetMenuConfigItems(menuId);
            }

            return result;
        }

        #endregion

        #region 菜单配置项

        /// <summary>
        /// 菜单配置项
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
        {
            await SysMenuConfigService.SaveMst(data);

            // 查询菜单配置项数据

            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, data.MstId);
            if (menuConfigIds.Any())
            {
                var saveCache = await SysMenuConfigService.GetByMstId(data.MstId);
                if (saveCache != null)
                {
                    await MenuCacheService.SetUserMenuCache(UserContextService.TenantId, UserContextService.UserId.ToString(), saveCache);
                }
            }

                

            return true;
        }

        /// <summary>
        /// 获取菜单的所有配置项
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(decimal menuId)
        {
            var result = new List<SysMenuConfigOutDto>();

            // 先查缓存
            result = await MenuCacheService.GetMenuConfigCache<List<SysMenuConfigOutDto>>(HttpContextHelper.TenantId, menuId);
            if (result != null)
            {
                return result;
            }

            result = await SysMenuConfigService.GetByMstId(menuId);

            return result;
        }

        /// <summary>
        /// 获取当前登录用户可见的系统导航树
        /// </summary>
        /// <remarks>
        /// 数据来源与菜单授权完全一致：超管取全部菜单，普通用户只取 Token 里的 MenuIds；
        /// 并把“被授权节点的所有祖先”补回来，避免父目录没单独授权导致子页面在导航里消失。
        /// 只返回 Type = 菜单/页签 且 IsVisible 的节点，按钮不参与导航。
        /// </remarks>
        public async Task<List<MenuTreeOut>> GetMyMenusAsync()
        {
            var (_, isSuperAdmin) = await SysRoleUserService.GetRoleIdsByUserId(HttpContextHelper.UserId);

            var menus = await DbNow.Queryable<SysMenu>()
                .NotDel()
                .Where(x => x.IsVisible)
                // 停用的节点（含其下级）不再出现在导航里
                .Where(x => x.IsEnabled)
                .Where(x => x.Type == SysMenuEnum.Menu || x.Type == SysMenuEnum.Tab)
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            if (!isSuperAdmin)
            {
                var granted = HttpContextHelper.MenuIds;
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

            var apps = await LoadAppMapAsync();

            return BuildMenuTree(menus, 0, apps);
        }

        /// <summary>
        /// 加载当前租户下启用的应用配置（Code → SysApp），供导航树拼「所属应用」信息
        /// </summary>
        /// <remarks>
        /// 只取启用的应用；编码比较忽略大小写，避免手工建数据时大小写不一致导致菜单找不到应用。
        /// </remarks>
        internal async Task<Dictionary<string, SysApp>> LoadAppMapAsync()
        {
            var apps = await DbNow.Queryable<SysApp>().NotDel().Where(x => x.IsEnabled).ToListAsync();

            return apps
                .Where(x => !string.IsNullOrWhiteSpace(x.Code))
                .GroupBy(x => x.Code!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 把扁平菜单列表组织成树（按 MstId 递归归组，子节点按 OrderNo 排序）
        /// </summary>
        /// <param name="menus">同一身份的可见菜单全量</param>
        /// <param name="parentId">父级主键</param>
        /// <param name="apps">应用配置字典（Code → 应用），可为空</param>
        /// <returns></returns>
        private static List<MenuTreeOut> BuildMenuTree(List<SysMenu> menus, decimal parentId, Dictionary<string, SysApp>? apps = null)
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

        #endregion

    }

    public interface ISysMenuService : IBaseMstServiceT<SysMenu, SysMenuListSaveDto<SysMenuSaveDto>, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>, IBaseServiceT<SysMenu, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>
    {
        /// <summary>
        /// 获取当前登录用户可见的系统导航树
        /// </summary>
        /// <returns></returns>
        Task<List<MenuTreeOut>> GetMyMenusAsync();

        /// <summary>
        /// 获取菜单配置的授权码信息
        /// </summary>
        /// <param name="menuIds"></param>
        /// <returns></returns>
        Task<List<string>> GetPermissionCodesByIds(List<decimal> menuIds);

        /// <summary>
        /// 当前租户被「是否可见」关掉的按钮权限码（超级管理员的按钮黑名单）
        /// </summary>
        Task<List<string>> GetHiddenPermissionCodesAsync();

        /// <summary>
        /// 启用/停用菜单（停用连带整棵子树失效）
        /// </summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);

        Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(decimal menuId);

        Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(decimal menuId);

        Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data);

        Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data);

        /// <summary>
        /// 根据JSON转换成对象
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<JsonMenuRepDto> JsonToObj(JsonMenuReqDto data);

        Task<List<MenuFieldTypeDto>> GetAllTypes();
    }

}
