using BaseCore.DBCore.ViewModel;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 当前登录用户偏好的进程内快照（由 <c>MainLayout</c> 启动时灌入）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么要有这份静态快照：<c>EntityCrud</c> 这类通用组件每页都在用，但它们是普通
    /// Razor 组件、拿不到外壳的状态；为了一个「每页条数」让每个列表组件各自请求一次
    /// <c>/api/SysUserSetting/Load</c> 是不可接受的（一个二级页面里可能嵌三四个格子）。
    /// 外壳（MainLayout）每次初始化读一次，写进这里，通用组件直接读静态值。
    /// </para>
    /// <para>
    /// 作用域说明：界面是 Blazor WebAssembly/Server 的交互式渲染，一个浏览器标签一份运行时，
    /// 这份静态值只服务于当前标签页；多账号同浏览器不同标签互不影响。
    /// </para>
    /// </remarks>
    public static class UiUserPrefs
    {
        /// <summary>默认每页条数（用户没设过时 20，与后端默认一致）</summary>
        public static int PageSize { get; private set; } = 20;

        /// <summary>界面密度：comfortable / compact</summary>
        public static string? Density { get; private set; }

        /// <summary>主题色：teal / blue / indigo / green / graphite</summary>
        public static string? ThemeColor { get; private set; }

        /// <summary>主题模式：light / dark / auto（auto = 跟随系统）</summary>
        public static string? ThemeMode { get; private set; }

        /// <summary>登录后默认首页（站内路径）</summary>
        public static string? HomePath { get; private set; }

        /// <summary>用后端读到的个人设置刷新快照；<paramref name="setting"/> 为 null 时回到默认值</summary>
        public static void Apply(SysUserSettingOutDto? setting)
        {
            PageSize = setting?.PageSize is > 0 ? setting.PageSize : 20;
            Density = string.IsNullOrWhiteSpace(setting?.Density) ? null : setting!.Density;
            ThemeColor = string.IsNullOrWhiteSpace(setting?.ThemeColor) ? null : setting!.ThemeColor;
            ThemeMode = string.IsNullOrWhiteSpace(setting?.ThemeMode) ? null : setting!.ThemeMode;
            HomePath = string.IsNullOrWhiteSpace(setting?.HomePath) ? null : setting!.HomePath;
        }
    }
}
