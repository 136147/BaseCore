namespace BaseCore.Admin.Infrastructure;

/// <summary>一次确认弹窗的内容与按钮文案</summary>
public sealed class UiConfirmRequest
{
    /// <summary>标题</summary>
    public string Title { get; init; } = "请确认";

    /// <summary>正文（可多行；纯文本，不解析 HTML）</summary>
    public string? Message { get; init; }

    /// <summary>确认按钮文案</summary>
    public string ConfirmText { get; init; } = "确定";

    /// <summary>取消按钮文案</summary>
    public string CancelText { get; init; } = "取消";

    /// <summary>危险动作（删除等）：确认按钮用红色</summary>
    public bool Danger { get; init; }
}

/// <summary>
/// 框架自己的确认弹窗（替代浏览器原生 <c>confirm()</c>）。
/// </summary>
/// <remarks>
/// 为什么不用 <c>IJSRuntime.InvokeAsync&lt;bool&gt;("confirm", ...)</c>：
/// 原生 confirm 的样式跟随浏览器/系统主题，和界面完全不是一套，还会在移动端被当成“网页弹窗”拦掉，
/// 更麻烦的是它阻塞 JS 线程、无法做「危险动作红色按钮 + 说明文字 + 回车确认」这类细节。
/// 做法照 <see cref="UiToastService"/>：Scoped 服务 + 一个订阅者（<c>UiConfirmHost</c> 挂在 MainLayout），
/// 调用方 <c>await Confirm.AskAsync(new UiConfirmRequest { ... })</c> 拿到 true/false。
/// 同一时刻只显示一个：新的请求会把上一个按「取消」结束，避免界面卡住等一个永远不来的回答。
/// </remarks>
public sealed class UiConfirmService
{
    private TaskCompletionSource<bool>? _pending;

    /// <summary>当前展示中的请求（null 表示没有弹窗）</summary>
    public UiConfirmRequest? Current { get; private set; }

    /// <summary>展示内容变化时触发（订阅方负责重绘）</summary>
    public event Action? Changed;

    /// <summary>弹一个确认框并等待用户选择</summary>
    public Task<bool> AskAsync(UiConfirmRequest request)
    {
        // 上一个还没回答就来了新的：先把它当“取消”，否则它的 await 永远不会返回
        _pending?.TrySetResult(false);

        var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = source;
        Current = request;
        Changed?.Invoke();
        return source.Task;
    }

    /// <summary>用户点了确认</summary>
    public void Accept() => Complete(true);

    /// <summary>用户点了取消/关闭</summary>
    public void Cancel() => Complete(false);

    private void Complete(bool result)
    {
        var source = _pending;
        _pending = null;
        Current = null;
        Changed?.Invoke();
        source?.TrySetResult(result);
    }
}
