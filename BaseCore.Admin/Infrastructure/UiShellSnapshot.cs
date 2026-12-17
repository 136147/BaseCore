using BaseCore.DBCore.ViewModel;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 外壳（侧栏 + 顶栏 + 品牌）在预渲染阶段算出来的快照，经 <c>PersistentComponentState</c> 带进交互式电路。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么需要它：后台是全站「预渲染 + 交互式接管」。电路里布局的 <c>OnInitializedAsync</c> 至少要读一次
    /// Redis 会话，<c>await</c> 会真正让出线程，Blazor 于是先把组件画成一帧「还没有会话」的样子——
    /// 侧栏「暂无可见菜单」、品牌回落「管理后台」、身份标签变成「租户」，等会话回来再跳回真实内容。
    /// 用户看到的就是「刷新一次、界面出现两次」（2026-11-24 用 CDP 逐帧实测：41 个菜单节点 → 0 个 → 41 个，
    /// 中间那一帧就是它）。
    /// </para>
    /// <para>
    /// 把渲染外壳需要的数据在预渲染时序列化下来，电路首帧就能同步画成与预渲染完全一致的样子。
    /// <b>只放展示数据</b>：访问令牌、刷新令牌一律不进快照——这段状态虽然由数据保护加密，但终究会下发到浏览器。
    /// </para>
    /// </remarks>
    public sealed class UiShellSnapshot
    {
        // ===== 会话里用于渲染的部分 =====

        public string? Account { get; set; }

        public string? DisplayName { get; set; }

        public string? AvatarUrl { get; set; }

        public string TenantId { get; set; } = string.Empty;

        public string? TenantName { get; set; }

        public bool IsPlatformUser { get; set; }

        public bool IsSuperAdmin { get; set; }

        public string? HomePath { get; set; }

        public List<string> PermissionCodes { get; set; } = new();

        public List<string> HiddenPermissionCodes { get; set; } = new();

        public List<MenuTreeOut> Menus { get; set; } = new();

        // ===== 品牌（界面名称 / Logo / 页脚 / 主色） =====

        public string? Title { get; set; }

        public string? Logo { get; set; }

        public string? Footer { get; set; }

        public string? PrimaryColor { get; set; }

        /// <summary>从预渲染阶段拿到的会话与品牌生成快照</summary>
        public static UiShellSnapshot From(UiSession session, UiProfileOut? profile)
        {
            return new UiShellSnapshot
            {
                Account = session.Account,
                DisplayName = session.DisplayName,
                AvatarUrl = session.AvatarUrl,
                TenantId = session.TenantId,
                TenantName = session.TenantName,
                IsPlatformUser = session.IsPlatformUser,
                IsSuperAdmin = session.IsSuperAdmin,
                HomePath = session.HomePath,
                PermissionCodes = session.PermissionCodes,
                HiddenPermissionCodes = session.HiddenPermissionCodes,
                Menus = session.Menus,
                Title = profile?.Title,
                Logo = profile?.Logo,
                Footer = profile?.Footer,
                PrimaryColor = profile?.PrimaryColor
            };
        }

        /// <summary>
        /// 还原成一份「只够渲染」的会话：<see cref="UiSession.Token"/> 为空。
        /// 发接口请求时走的是 <see cref="UiSessionAccessor.GetFreshAsync"/>（从 Redis 取真会话），
        /// 所以这份副本只用于画界面，不会被拿去调接口。
        /// </summary>
        public UiSession ToSession()
        {
            return new UiSession
            {
                Account = Account,
                DisplayName = DisplayName,
                AvatarUrl = AvatarUrl,
                TenantId = TenantId,
                TenantName = TenantName,
                IsPlatformUser = IsPlatformUser,
                IsSuperAdmin = IsSuperAdmin,
                HomePath = HomePath,
                PermissionCodes = PermissionCodes,
                HiddenPermissionCodes = HiddenPermissionCodes,
                Menus = Menus
            };
        }

        /// <summary>还原品牌；一个字段都没有时返回 null（让调用方照旧去请求）</summary>
        public UiProfileOut? ToProfile()
        {
            if (Title is null && Logo is null && Footer is null && PrimaryColor is null)
            {
                return null;
            }

            return new UiProfileOut
            {
                Title = Title ?? string.Empty,
                Logo = Logo,
                Footer = Footer,
                PrimaryColor = PrimaryColor ?? string.Empty
            };
        }
    }
}
