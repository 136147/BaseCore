namespace BaseCore.Admin.Components.Shared;

/// <summary>
/// 弹窗网格的翻页请求（<see cref="ModalGrid"/> 的 <c>OnPageChange</c> 参数）。
/// </summary>
/// <remarks>
/// 两个值一起给：改每页条数时页号会重置成 1，父组件不必自己判断是「翻页」还是「改条数」。
/// </remarks>
/// <param name="PageIndex">目标页号（从 1 开始）</param>
/// <param name="PageSize">目标每页条数</param>
public readonly record struct ModalGridPageRequest(int PageIndex, int PageSize);
