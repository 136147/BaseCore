// MessageActionNames.cs：按钮动作（权限码）→ 显示名；菜单里找不到就退回权限码本身，订阅页与模板页共用。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 按钮动作（权限码）→ 显示名。菜单里找不到就退回权限码本身，避免界面上出现空白。
/// 订阅页与模板页共用，保证两处显示完全一致。
/// </summary>
internal static class MessageActionNames
{
    public static async Task<Dictionary<string, string>> LoadAsync(ISqlSugarClient db, IEnumerable<string?> actionCodes)
    {
        var codes = actionCodes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct().ToList();
        if (codes.Count == 0)
        {
            return [];
        }

        var sysMenus = await DbScope.ForPlatform(db.Queryable<SysMenu>())
            .Where(x => x.PermissionCode != null && codes.Contains(x.PermissionCode))
            .ToListAsync();
        var platMenus = await DbScope.ForPlatform(db.Queryable<PlatMenu>())
            .Where(x => x.PermissionCode != null && codes.Contains(x.PermissionCode))
            .ToListAsync();

        var parentIds = sysMenus.Select(x => x.MstId).Concat(platMenus.Select(x => x.MstId)).ToList();
        var parentNames = new Dictionary<decimal, string>();
        var ids = parentIds.Where(x => x > 0).Distinct().ToList();
        if (ids.Count > 0)
        {
            var sysParents = await DbScope.ForPlatform(db.Queryable<SysMenu>()).Where(x => ids.Contains(x.Id)).ToListAsync();
            var platParents = await DbScope.ForPlatform(db.Queryable<PlatMenu>()).Where(x => ids.Contains(x.Id)).ToListAsync();
            foreach (var item in sysParents)
            {
                parentNames[item.Id] = item.Name ?? string.Empty;
            }

            foreach (var item in platParents)
            {
                parentNames[item.Id] = item.Name ?? string.Empty;
            }
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in sysMenus)
        {
            result[menu.PermissionCode!] = Compose(menu.Name, menu.MstId, parentNames);
        }

        foreach (var menu in platMenus)
        {
            result[menu.PermissionCode!] = Compose(menu.Name, menu.MstId, parentNames);
        }

        return result;
    }

    public static string Compose(string? buttonName, decimal parentId, IReadOnlyDictionary<decimal, string> parentNames)
        => parentNames.TryGetValue(parentId, out var parent) && !string.IsNullOrWhiteSpace(parent)
            ? parent + " · " + buttonName
            : buttonName ?? string.Empty;

    /// <summary>
    /// 把「一个模板/订阅绑定的多个动作」拼成显示名（顿号分隔；菜单里找不到就用权限码本身）。
    /// </summary>
    /// <remarks>
    /// 多动作模板的列表/详情列都走这里：单值数据只有一个名字，输出与旧版完全一致。
    /// </remarks>
    public static async Task<string?> DisplayAsync(ISqlSugarClient db, string? actionCode, string? actionCodes)
    {
        var codes = MessageActionCodes.Split(actionCode, actionCodes);
        if (codes.Count == 0)
        {
            return null;
        }

        var names = await LoadAsync(db, codes);
        return ComposeNames(codes, names);
    }

    /// <summary>用已加载好的「动作码 → 显示名」字典拼多动作显示名。</summary>
    public static string? ComposeNames(IReadOnlyList<string> codes, IReadOnlyDictionary<string, string> names)
    {
        if (codes.Count == 0)
        {
            return null;
        }

        return string.Join("、", codes.Select(x => names.TryGetValue(x, out var name) ? name : x));
    }

    /// <summary>
    /// 当前身份可见的按钮动作（菜单按钮的权限码），显示名 = 「菜单 · 按钮」。
    /// 订阅页与模板页共用；按身份分域：平台身份只查 PLAT_MENU，租户身份只查 SYS_MENU
    /// （平台身份会绕过全局租户过滤器，两张表一起下发会把各租户的按钮也带进平台下拉）。
    /// 没有身份上下文（后台任务/自检）时才两张表都取。
    /// </summary>
    public static async Task<List<MessageActionOptionDto>> LoadOptionsAsync(ISqlSugarClient db)
    {
        var isPlatform = HttpContextHelper.IsPlatformUser;
        var tenantId = HttpContextHelper.TenantId;
        var includeSys = !isPlatform;
        var includePlat = isPlatform || string.IsNullOrEmpty(tenantId);

        // 菜单量很小，一次取回：既要知道按钮自己是否启用，也要能沿着 MstId 检查祖先，
        // 否则「停用了父页签、按钮本身还是启用」的动作仍会出现在模板/订阅的下拉里。
        var sysMenus = includeSys
            ? await db.Queryable<SysMenu>().Where(x => !x.IsDeleted).ToListAsync()
            : new List<SysMenu>();
        var platMenus = includePlat
            ? await db.Queryable<PlatMenu>().Where(x => !x.IsDeleted).ToListAsync()
            : new List<PlatMenu>();

        var sysById = sysMenus.ToDictionary(x => x.Id);
        var platById = platMenus.ToDictionary(x => x.Id);

        var parentNames = new Dictionary<decimal, string>();
        foreach (var item in sysMenus)
        {
            parentNames[item.Id] = item.Name ?? string.Empty;
        }

        foreach (var item in platMenus)
        {
            parentNames[item.Id] = item.Name ?? string.Empty;
        }

        // 按钮所属「页面」索引：模板的「跳转路径」要按动作所属页面来选，所以这里把
        // 每个非按钮节点（页签/菜单）的编码、名称、路径登记下来，并拼成可点击的完整地址。
        var sysPages = BuildPageIndex(sysMenus.Select(x => (x.Id, x.Type == SysMenuEnum.Button, x.Code, x.Name, x.Path, x.AppCode)));
        var platPages = BuildPageIndex(platMenus.Select(x => (x.Id, x.Type == SysMenuEnum.Button, x.Code, x.Name, x.Path, x.AppCode)));

        var actions = new Dictionary<string, MessageActionOptionDto>(StringComparer.OrdinalIgnoreCase);

        bool SysEnabled(decimal id) => !sysById.TryGetValue(id, out var node) || node.IsEnabled;
        decimal SysParent(decimal id) => sysById.TryGetValue(id, out var node) ? node.MstId : 0;
        bool PlatEnabled(decimal id) => !platById.TryGetValue(id, out var node) || node.IsEnabled;
        decimal PlatParent(decimal id) => platById.TryGetValue(id, out var node) ? node.MstId : 0;

        foreach (var menu in sysMenus.Where(x => x.Type == SysMenuEnum.Button
                                                 && x.PermissionCode != null
                                                 && IsEnabledChain(x.Id, SysParent, SysEnabled)))
        {
            AddOption(actions, menu.PermissionCode, menu.Name, menu.MstId, parentNames,
                FindPage(menu.MstId, SysParent, sysPages, sysById.TryGetValue(menu.MstId, out var parentNode) && parentNode.Type == SysMenuEnum.Tab));
        }

        foreach (var menu in platMenus.Where(x => x.Type == SysMenuEnum.Button
                                                  && x.PermissionCode != null
                                                  && IsEnabledChain(x.Id, PlatParent, PlatEnabled)))
        {
            AddOption(actions, menu.PermissionCode, menu.Name, menu.MstId, parentNames,
                FindPage(menu.MstId, PlatParent, platPages, platById.TryGetValue(menu.MstId, out var parentNode) && parentNode.Type == SysMenuEnum.Tab));
        }

        return actions.Values.OrderBy(x => x.Name).ToList();
    }

    /// <summary>页面索引：节点 Id → (编码, 名称, 完整地址)，只收非按钮且带路径的节点。</summary>
    private static Dictionary<decimal, (string? Code, string? Name, string? Path)> BuildPageIndex(
        IEnumerable<(decimal Id, bool IsButton, string? Code, string? Name, string? Path, string? AppCode)> nodes)
    {
        var pages = new Dictionary<decimal, (string? Code, string? Name, string? Path)>();
        foreach (var node in nodes)
        {
            if (!node.IsButton && !string.IsNullOrWhiteSpace(node.Path))
            {
                pages[node.Id] = (node.Code, node.Name, BuildPagePath(node.AppCode, node.Code, node.Path));
            }
        }

        return pages;
    }

    /// <summary>
    /// 菜单里配置的 Path 是站内路由（如 <c>/plat/tenant</c>），消息里要的是能直接点的完整地址：
    /// 内置页拼后台前缀 <c>/admin</c>；外部应用（如 jobhost）走承载页 <c>/admin/extapp/{菜单编码}</c>。
    /// </summary>
    private static string BuildPagePath(string? appCode, string? code, string path)
    {
        if (!string.IsNullOrWhiteSpace(appCode)
            && !string.Equals(appCode, "local", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(code) ? "/admin" + path : "/admin/extapp/" + code;
        }

        return "/admin" + path;
    }

    /// <summary>
    /// 从按钮的父节点往上找所属页面：优先最近的页签（<c>Type == Tab</c>），
    /// 找不到就退到最近一个带 Path 的节点；路径信息用于模板「跳转路径」下拉。
    /// </summary>
    private static (string? Code, string? Name, string? Path) FindPage(
        decimal id,
        Func<decimal, decimal> parentOf,
        IReadOnlyDictionary<decimal, (string? Code, string? Name, string? Path)> pages,
        bool parentIsTab)
    {
        (string? Code, string? Name, string? Path)? fallback = null;
        var seen = new HashSet<decimal>();
        var current = id;
        var currentIsTab = parentIsTab;
        while (current > 0 && seen.Add(current))
        {
            if (pages.TryGetValue(current, out var page))
            {
                if (currentIsTab)
                {
                    return page;
                }

                fallback ??= page;
            }

            currentIsTab = false;
            current = parentOf(current);
        }

        return fallback ?? (null, null, null);
    }

    /// <summary>沿 MstId 往上检查节点与全部祖先是否启用（防环：节点数收敛）。</summary>
    private static bool IsEnabledChain(decimal id, Func<decimal, decimal> parentOf, Func<decimal, bool> enabledOf)
    {
        var seen = new HashSet<decimal>();
        var current = id;
        while (current > 0 && seen.Add(current))
        {
            if (!enabledOf(current))
            {
                return false;
            }

            current = parentOf(current);
        }

        return true;
    }

    private static void AddOption(
        Dictionary<string, MessageActionOptionDto> actions,
        string? permissionCode,
        string? buttonName,
        decimal parentId,
        IReadOnlyDictionary<decimal, string> parentNames,
        (string? Code, string? Name, string? Path) page)
    {
        if (string.IsNullOrWhiteSpace(permissionCode) || actions.ContainsKey(permissionCode))
        {
            return;
        }

        var menuName = parentNames.TryGetValue(parentId, out var parent) ? parent : null;
        actions[permissionCode] = new MessageActionOptionDto
        {
            Code = permissionCode,
            Name = string.IsNullOrWhiteSpace(menuName) ? buttonName ?? permissionCode : menuName + " · " + buttonName,
            MenuName = menuName,
            PageCode = page.Code,
            PageName = page.Name,
            PagePath = page.Path
        };
    }
}

