namespace BaseCore.Admin.Infrastructure;

/// <summary>气泡提示的语义级别（决定图标与左侧色条）</summary>
public enum UiToastLevel
{
    /// <summary>普通说明</summary>
    Info,

    /// <summary>操作成功</summary>
    Success,

    /// <summary>错误/失败</summary>
    Danger
}

/// <summary>一条气泡提示</summary>
/// <param name="Id">自增序号，用作渲染 key（同一条提示可以重复弹出）</param>
/// <param name="Text">提示正文</param>
/// <param name="Level">语义级别</param>
/// <param name="Seconds">自动消失秒数（&lt;=0 表示不自动消失）</param>
public sealed record UiToastMessage(long Id, string Text, UiToastLevel Level, int Seconds);

/// <summary>
/// 气泡提示（Toast）的进程内消息总线。
/// </summary>
/// <remarks>
/// 为什么要有它：页面里的长说明（比如基础数据的维护提示、导入导出的校验结果）塞进版面会把布局挤变形，
/// 而 BootstrapBlazor 的 Toast 只能在交互式组件里用、需要注册它自己的服务，这里的场景（布局层统一弹一次）用它不顺手。
/// 做法是最小实现：Scoped 服务 + 一个订阅者（<c>UiToastHost</c> 挂在 MainLayout 上），
/// 谁都能 <c>Toast.Show("…")</c> 弹一条，右下角叠一列气泡，几秒后自己消失。
/// </remarks>
public sealed class UiToastService
{
    private long _sequence;

    /// <summary>新增一条提示时触发（订阅方负责渲染）</summary>
    public event Action<UiToastMessage>? Shown;

    /// <summary>弹一条提示</summary>
    /// <param name="text">提示正文（空字符串直接忽略）</param>
    /// <param name="level">语义级别，默认普通说明</param>
    /// <param name="seconds">自动消失秒数，默认 4 秒；&lt;=0 表示一直留着直到手动关闭</param>
    public void Show(string? text, UiToastLevel level = UiToastLevel.Info, int seconds = 4)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var message = new UiToastMessage(Interlocked.Increment(ref _sequence), text.Trim(), level, seconds);
        Shown?.Invoke(message);
    }

    /// <summary>成功提示</summary>
    public void Success(string? text, int seconds = 4) => Show(text, UiToastLevel.Success, seconds);

    /// <summary>错误提示（默认留久一点，方便看清）</summary>
    public void Danger(string? text, int seconds = 6) => Show(text, UiToastLevel.Danger, seconds);
}
