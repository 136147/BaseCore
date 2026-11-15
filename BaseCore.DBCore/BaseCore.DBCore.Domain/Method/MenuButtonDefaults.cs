namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// 菜单按钮的出厂默认口径（目前只有「是否可见」）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 两个开关分工（2026-11-14 用户口径）：<c>IsEnabled</c> 是功能开关——停用 = 角色授权不授予、
    /// 消息模板/订阅的按钮动作列表里查不到、接口 403（<c>ButtonVisibilityFilter</c>）；
    /// <c>IsVisible</c> 只是界面显示开关——关掉 = 前端不画这个入口，角色授权与接口调用照常。
    /// </para>
    /// <para>
    /// 敏感接口（删除日志这类）不该给操作员一个可点的界面入口，但又必须能被角色授权、被接口调用，
    /// 所以这些按钮出厂就写成 <c>IsVisible = false</c>：授权弹窗里照样勾得到（它只看 <c>IsEnabled</c>），
    /// 页面上没有入口。加新条目时想清楚「这个按钮是不是只给接口用」，别把普通 CRUD 按钮写进来。
    /// </para>
    /// <para>
    /// 这里只影响**建行**（新库、新租户、补齐种子、旧行归一）；存量库靠 <c>DBInit.Schema.BackfillHiddenButtons</c>
    /// 一次性回填。用户之后手工把开关拨回去，种子不会每轮启动再改回来。
    /// </para>
    /// </remarks>
    public static class MenuButtonDefaults
    {
        /// <summary>出厂不显示界面入口的按钮权限码（授权树里照常可勾）。</summary>
        public static readonly IReadOnlySet<string> HiddenPermissionCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // 日志类删除：日志页不放删除入口，需要的人给角色授权后走接口
            "api_access_log:del",
            "sys_number_log:del",
            "sys_operation_log:del",
            // 平台侧同一批日志页的删除（平台菜单里是独立的三行，权限码带 plat_ 前缀）
            "plat_api_access_log:del",
            "plat_operation_log:del"
        };

        /// <summary>这个权限码的按钮是否隐藏界面入口。</summary>
        public static bool IsHidden(string? permissionCode)
            => !string.IsNullOrWhiteSpace(permissionCode) && HiddenPermissionCodes.Contains(permissionCode.Trim());

        /// <summary>建行时用的「是否可见」默认值（<c>true</c> = 页面画入口）。</summary>
        public static bool ResolveVisible(string? permissionCode) => !IsHidden(permissionCode);
    }
}
