namespace BaseCore.Admin.Components.Layout
{
    /// <summary>
    /// 左侧导航的折叠状态（每个 Blazor 电路一份）。
    /// </summary>
    /// <remarks>
    /// 默认全部展开；用户点击某一级菜单后只记住"被收起"的那些节点，
    /// 这样新增菜单不需要任何初始化逻辑，导航到别的页面再回来时折叠状态还在。
    /// </remarks>
    public sealed class NavMenuState
    {
        private readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>该节点是否处于收起状态</summary>
        public bool IsCollapsed(string key) => !string.IsNullOrEmpty(key) && _collapsed.Contains(key);

        /// <summary>切换展开/收起</summary>
        public void Toggle(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            if (!_collapsed.Remove(key))
            {
                _collapsed.Add(key);
            }
        }

        /// <summary>展开指定节点</summary>
        /// <remarks>
        /// 侧栏收起（只剩图标）时点一级模块，要先保证它的子菜单是展开的——
        /// 这时不能走 <see cref="Toggle"/>：那个模块本来就是展开态，Toggle 反而会把它收起来，
        /// 用户看到的就是「点了一下，侧栏弹出来但里面还是空的」。
        /// </remarks>
        public void Expand(string key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                _collapsed.Remove(key);
            }
        }

        /// <summary>全部展开</summary>
        public void ExpandAll() => _collapsed.Clear();
    }
}
