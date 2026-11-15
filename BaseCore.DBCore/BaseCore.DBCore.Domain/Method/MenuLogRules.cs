namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// 菜单按钮「记录操作日志」的统一判定——查询类动作一律不记录。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 规则：按钮的权限码动作（<c>{编码}:{动作}</c> 的最后一段）属于只读动作时，
    /// <c>IsLogOperation</c> 固定为 <c>false</c>，界面上的开关只是显示，保存时由服务端强制关闭。
    /// 查询不改数据，记下来只会淹没真正的写操作；以前只对 <c>:list</c> 生效，别的查询动作
    /// （<c>:query</c>、<c>:get</c>、<c>:detail</c>…）在菜单管理里还留着「开」的死开关。
    /// </para>
    /// <para>
    /// 三处必须用同一个判定：菜单种子（<see cref="DBInit"/> / DBInit.Menus）、
    /// 老库一次性回填（DBInit.Schema）、菜单保存（SysMenuService / PlatMenuService）。
    /// 新增查询类动作时只改 <see cref="QueryActions"/>。
    /// </para>
    /// </remarks>
    public static class MenuLogRules
    {
        /// <summary>
        /// 只读动作名（权限码动作段 / 控制器动作名的前缀归一化结果）。
        /// </summary>
        private static readonly HashSet<string> QueryActions = new(StringComparer.OrdinalIgnoreCase)
        {
            "list",
            "query",
            "get",
            "detail",
            "tree",
            "page",
            "count",
            "stat",
            "stats",
            "search",
            "options",
            "view"
        };

        /// <summary>
        /// 该动作名是否属于查询（只读）。
        /// </summary>
        public static bool IsQueryAction(string? action)
        {
            return !string.IsNullOrWhiteSpace(action) && QueryActions.Contains(action.Trim());
        }

        /// <summary>
        /// 取权限码的动作段：<c>sys_user:list</c> → <c>list</c>；没有冒号时整串当作动作。
        /// </summary>
        public static string ActionOf(string? permissionCode)
        {
            if (string.IsNullOrWhiteSpace(permissionCode))
            {
                return string.Empty;
            }

            var code = permissionCode.Trim();
            var index = code.LastIndexOf(':');
            return (index >= 0 ? code[(index + 1)..] : code).Trim();
        }

        /// <summary>
        /// 该权限码是否指向查询接口（按钮类型才有权限码，由调用方保证传按钮的码）。
        /// </summary>
        public static bool IsQueryPermission(string? permissionCode)
        {
            return IsQueryAction(ActionOf(permissionCode));
        }

        /// <summary>
        /// 该权限码对应按钮是否应该记录操作日志（查询类 = 不记录）。
        /// </summary>
        public static bool ShouldLog(string? permissionCode)
        {
            return !IsQueryPermission(permissionCode);
        }
    }
}
