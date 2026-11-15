namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面权限判定服务（Scoped）。
    /// </summary>
    /// <remarks>
    /// 登录时服务端会把「菜单上挂的权限码」（<c>{控制器下划线}:{动作}</c>，例如 <c>sys_user:add</c>）随会话写进
    /// <see cref="UiSession.PermissionCodes"/>，超级管理员直接放行。
    /// 组件的按钮显隐统一走这里，避免每个页面各写一遍「取会话 → 比字符串」。
    /// 一次电路内只读一次会话（<see cref="UiSessionAccessor"/> 自身已带缓存），登出后由它失效。
    /// </remarks>
    public sealed class UiPermissionService(UiSessionAccessor SessionAccessor)
    {
        private bool _loaded;
        private bool _isSuperAdmin;
        private bool _isPlatformUser;
        private HashSet<string> _codes = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 被菜单管理「是否可见」关掉的按钮权限码：对所有人（含超级管理员）都不再授权
        /// </summary>
        /// <remarks>
        /// 超级管理员平时是「不看权限码直接放行」的，但「是否可见」表达的是「这个按钮关掉了」，
        /// 而不是「没授权给某人」——所以它必须连超管一起压掉，否则开关形同虚设。
        /// </remarks>
        private HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>当前登录身份是否超级管理员（未登录为 false）</summary>
        public bool IsSuperAdmin => _isSuperAdmin;

        /// <summary>当前登录身份是否平台管理员（未登录为 false）</summary>
        public bool IsPlatformUser => _isPlatformUser;

        /// <summary>读取并缓存当前会话里的权限码集合</summary>
        public async Task LoadAsync()
        {
            if (_loaded)
            {
                return;
            }

            var session = await SessionAccessor.GetAsync();
            if (session is null)
            {
                // 未登录（或预渲染阶段还拿不到会话）：保持空集合，且不标记已加载，
                // 否则交互式电路里会一直沿用「没有任何权限」的结论。
                return;
            }

            _isSuperAdmin = session.IsSuperAdmin;
            _isPlatformUser = session.IsPlatformUser;
            _codes = new HashSet<string>(session.PermissionCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            _hidden = new HashSet<string>(session.HiddenPermissionCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            _loaded = true;
        }

        /// <summary>
        /// 某个权限码对应的按钮是否被关掉（对超管同样生效）。
        /// </summary>
        /// <remarks>
        /// 服务端下发的「要隐藏入口的码」既包含「是否可见」取消勾选的按钮，也包含「是否启用」停用的节点与它的子树。
        /// 界面只关心「画不画这个入口」，两种原因在这里合并成一份；**接口能不能调**由服务端另外判
        /// （可见不影响授权，停用会让接口 403，见 <c>ButtonVisibilityFilter</c>）。
        /// </remarks>
        public bool IsHidden(string? code)
            => !string.IsNullOrWhiteSpace(code) && _hidden.Contains(code);

        /// <summary>是否拥有某个权限码（超级管理员恒为 true，除非入口被关掉/停用）</summary>
        public async Task<bool> HasAsync(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return true;
            }

            await LoadAsync();
            return !_hidden.Contains(code) && (_isSuperAdmin || _codes.Contains(code));
        }

        /// <summary>
        /// 是否拥有 <paramref name="prefix"/> + <paramref name="action"/> 拼出的权限码。
        /// 没给前缀（页面没有登记权限）时放行，保持原有行为。
        /// </summary>
        public async Task<bool> CanAsync(string? prefix, string action)
        {
            if (string.IsNullOrWhiteSpace(prefix) || string.IsNullOrWhiteSpace(action))
            {
                return true;
            }

            await LoadAsync();
            var code = prefix + ":" + action;
            return !_hidden.Contains(code) && (_isSuperAdmin || _codes.Contains(code));
        }

        /// <summary>
        /// 页面显式开关可覆盖权限判定（与 <c>EntityCrud</c> 的 AllowCreate/AllowEdit/AllowDelete 语义一致）。
        /// </summary>
        public async Task<bool> ResolveAsync(bool? explicitAllow, string? prefix, string action)
            => explicitAllow ?? await CanAsync(prefix, action);
    }
}
