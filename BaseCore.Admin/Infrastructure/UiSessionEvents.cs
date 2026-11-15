namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 会话失效广播：
/// <see cref="UiApiClient"/> 判定“登录状态已失效”时只负责广播，由布局统一弹窗并延时跳登录页。
/// </summary>
/// <remarks>
/// 不能让每个调用方各自提示——一屏并发的几个请求会同时失效，弹窗会叠好几层。
/// 这里只暴露事件，弹窗与倒计时都放在 <c>MainLayout</c>。
/// </remarks>
public sealed class UiSessionEvents
{
    /// <summary>会话失效（登录状态已失效 / 令牌被吊销）时触发</summary>
    public event Action? Expired;

    /// <summary>
    /// 菜单结构变了（新增/改名/删除菜单）时触发：左侧导航树是按登录时缓存的，
    /// 不重新拉一次的话“删掉的菜单刷新后还在”，所以由布局订阅后重取并回写会话。
    /// </summary>
    public event Action? MenusChanged;

    /// <summary>
    /// 「个人信息」保存成功时触发：显示名/头像被改过，布局要重读一次会话把顶栏换掉
    /// （会话缓存在布局里，不广播的话要等下一次整页刷新才看得到新头像）。
    /// </summary>
    public event Action? ProfileChanged;

    /// <summary>广播一次会话失效（可重入，布局侧做幂等）</summary>
    public void NotifyExpired() => Expired?.Invoke();

    /// <summary>广播一次“菜单结构已变化”</summary>
    public void NotifyMenusChanged() => MenusChanged?.Invoke();

    /// <summary>广播一次“个人资料已变化”</summary>
    public void NotifyProfileChanged() => ProfileChanged?.Invoke();
}
