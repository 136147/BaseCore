namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 页面等待态的 200ms 收口：接口返回后至少再停 200ms 再撤掉等待层或展示业务内容，
/// 与网格查询（EntityCrud 的 BusyOverlayHoldMs）保持同一口径，避免数据与等待动画同帧闪没。
/// </summary>
public static class UiWait
{
    public const int AfterResponseMs = 200;

    /// <summary>接口返回后调用：等待 200ms 再继续后面的界面切换。</summary>
    public static Task AfterResponseAsync() => Task.Delay(AfterResponseMs);
}
