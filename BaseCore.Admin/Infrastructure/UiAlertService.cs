namespace BaseCore.Admin.Infrastructure;

/// <summary>弹一次“接口报错”对话框需要的内容</summary>
/// <param name="Title">标题</param>
/// <param name="Message">错误内容（服务端原话）</param>
/// <param name="LogId">操作日志主键（消息ID），可在「操作日志」按该列精确查</param>
/// <param name="CloseText">关闭按钮文案</param>
public sealed record UiAlertRequest(string Title, string? Message, string? LogId, string CloseText = "知道了");

/// <summary>
/// “接口报错”对话框的进程内消息总线。
/// </summary>
/// <remarks>
/// 为什么要有它：接口一失败，错误文案经常很长（比如 23505 唯一索引、SQL 片段、连着日志ID），
/// 塞进右下角 Toast 会被挤成一米长的一条、换行几十行，用户根本读不下去。
/// 这里统一改成弹一个固定宽度（460px）的对话框：上面一行「消息ID」，下面是可滚动的错误原文，
/// 用户能一眼看清、也能把消息ID抄去「操作日志」查。
/// 订阅者是挂在 MainLayout 上的 <c>UiAlertHost</c>，谁都能调 <c>Alerts.Show(...)</c>。
/// </remarks>
public sealed class UiAlertService
{
    /// <summary>当前正在显示的对话框（null 表示没有）</summary>
    public UiAlertRequest? Current { get; private set; }

    /// <summary>对话框出现/关闭时触发（订阅方负责渲染）</summary>
    public event Action? Changed;

    /// <summary>弹一个对话框；同一时刻只显示一个（后到的替换前一个）</summary>
    public void Show(UiAlertRequest request)
    {
        if (request is null)
        {
            return;
        }

        Current = request;
        Changed?.Invoke();
    }

    /// <summary>关闭当前对话框</summary>
    public void Dismiss()
    {
        if (Current is null)
        {
            return;
        }

        Current = null;
        Changed?.Invoke();
    }
}
