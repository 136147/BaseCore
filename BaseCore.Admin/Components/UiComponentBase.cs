using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace BaseCore.Admin;

/// <summary>
/// 所有后台 Razor 组件的统一基类（<c>_Imports.razor</c> 里的 <c>@inherits</c> 会自动应用）。
/// 事件处理结束时通知浏览器端的 <c>busy.js</c> 收尾：按钮上的等待态跟服务端事件同生同灭，
/// 不依赖 DOM 变更/定时器去猜“接口是不是回来了”。
/// </summary>
public abstract class UiComponentBase : ComponentBase, IHandleEvent
{
    [Inject]
    protected IJSRuntime BusyJs { get; set; } = default!;

    async Task IHandleEvent.HandleEventAsync(EventCallbackWorkItem callback, object? arg)
    {
        var task = callback.InvokeAsync(arg);
        var shouldAwaitTask = task.Status != TaskStatus.RanToCompletion && task.Status != TaskStatus.Canceled;
        StateHasChanged();
        try
        {
            if (shouldAwaitTask)
            {
                try
                {
                    await task;
                }
                catch
                {
                    if (task.IsCanceled)
                    {
                        return;
                    }

                    throw;
                }

                StateHasChanged();
            }
        }
        finally
        {
            await NotifyEventDoneAsync(arg);
        }
    }

    private async Task NotifyEventDoneAsync(object? arg)
    {
        if (!RendererInfo.IsInteractive)
        {
            return;
        }

        // 只对点击/触摸类事件回传：输入框 @oninput / @onchange 很密集，没必要每条都多一次 JS 互操作。
        if (arg is not (MouseEventArgs or PointerEventArgs or TouchEventArgs))
        {
            return;
        }

        try
        {
            await BusyJs.InvokeVoidAsync("bcBusy.eventDone");
        }
        catch
        {
            // 电路已断开/组件已销毁时不重要：浏览器端有兜底超时，不能因为收尾失败把异常抛进事件管道
        }
    }
}

/// <summary>
/// 带布局的页面外壳（MainLayout / LoginLayout）用的基类：
/// 布局不能继承 <see cref="UiComponentBase"/>（它需要继承 <see cref="LayoutComponentBase"/> 才能渲染 @Body），
/// 所以这里重复一小段事件收尾逻辑。
/// </summary>
public abstract class UiLayoutComponentBase : LayoutComponentBase, IHandleEvent
{
    [Inject]
    protected IJSRuntime BusyJs { get; set; } = default!;

    async Task IHandleEvent.HandleEventAsync(EventCallbackWorkItem callback, object? arg)
    {
        var task = callback.InvokeAsync(arg);
        var shouldAwaitTask = task.Status != TaskStatus.RanToCompletion && task.Status != TaskStatus.Canceled;
        StateHasChanged();
        try
        {
            if (shouldAwaitTask)
            {
                try
                {
                    await task;
                }
                catch
                {
                    if (task.IsCanceled)
                    {
                        return;
                    }

                    throw;
                }

                StateHasChanged();
            }
        }
        finally
        {
            await NotifyEventDoneAsync(arg);
        }
    }

    private async Task NotifyEventDoneAsync(object? arg)
    {
        if (!RendererInfo.IsInteractive)
        {
            return;
        }

        if (arg is not (MouseEventArgs or PointerEventArgs or TouchEventArgs))
        {
            return;
        }

        try
        {
            await BusyJs.InvokeVoidAsync("bcBusy.eventDone");
        }
        catch
        {
            // 电路已断开时忽略
        }
    }
}
