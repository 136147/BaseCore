namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 可折叠区块（卡片）的展开状态记忆：按「Blazor 电路 + 当前路由 + 区块名」保存。
/// </summary>
/// <remarks>
/// 为什么需要它：切页签在 Blazor 里不是「隐藏页面」，而是把旧页面组件整个拆掉、按新路由再建一个，
/// 组件字段（<c>_aiExpanded</c> 这类）全都回到初始值。于是平台配置页上刚展开的卡片，
/// 切到别的页签再切回来就又收起来了 —— 菜单上「切换时刷新界面」明明禁用了。
/// <para>
/// 存的地方复用 <see cref="UiGridTabCache"/> 的面板级状态（同样是按电路、不落库、不串号）：
/// 关掉页签时 <c>NavTabBar</c> 会调 <c>RemoveByRoute</c> 一并清掉，下次打开就是默认折叠。
/// </para>
/// <para>
/// 用法：组件 <c>OnInitialized</c> 里 <c>_expanded = Fold.IsExpanded("config:ai")</c>（同步、不发请求，
/// 所以首帧就是对的，不会「先折叠再展开」），切换时 <c>Fold.SetExpanded("config:ai", _expanded)</c>。
/// 区块名自带命名空间前缀（如 <c>config:ai</c>、<c>channel:platform</c>），不同页面互不影响。
/// </para>
/// </remarks>
public sealed class UiFoldState(UiGridTabCache cache, NavigationManager navigation)
{
    /// <summary>取某个区块上次是否展开（没记录过 = 折叠，与各卡片的默认折叠一致）</summary>
    public bool IsExpanded(string name)
    {
        return cache.TryGetViewState(BuildKey(name), out var value)
               && string.Equals(value, "1", StringComparison.Ordinal);
    }

    /// <summary>记住某个区块的展开状态（收起来就把记录删掉，省得越攒越多）</summary>
    public void SetExpanded(string name, bool expanded)
    {
        cache.SetViewState(BuildKey(name), expanded ? "1" : null);
    }

    private string BuildKey(string name)
        => UiGridTabCache.BuildViewStateKey(new Uri(navigation.Uri).AbsolutePath, "fold:" + name);
}
