namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表执行的调用方上下文（从当前请求身份与显式租户范围整理出来）
/// </summary>
/// <remarks>
/// 数据源只认这个对象，不直接读 <c>HttpContext</c>：这样后台任务、单元测试、导出任务都能复用同一套执行逻辑。
/// </remarks>
public sealed class ReportQueryContext
{
    /// <summary>
    /// 当前身份所属租户（平台身份为 PLATFORM；基础数据页为 X-Act-Tenant 指向的租户）
    /// </summary>
    public string TenantId { get; init; } = string.Empty;

    /// <summary>
    /// 是否平台身份
    /// </summary>
    public bool IsPlatform { get; init; }

    /// <summary>
    /// 是否已通过跨租户授权（端点权限码校验）
    /// </summary>
    public bool AllowCrossTenant { get; init; }

    /// <summary>
    /// 跨租户执行范围（租户编码；空 = 当前租户）
    /// </summary>
    public List<string> TenantIds { get; init; } = [];

    /// <summary>
    /// 当前用户 Id
    /// </summary>
    public decimal UserId { get; init; }

    /// <summary>
    /// 当前账号
    /// </summary>
    public string? Account { get; init; }

    /// <summary>
    /// 执行时间（系统参数 @now 取它，保证同一轮多个租户用同一个时间点）
    /// </summary>
    public DateTime Now { get; init; } = DateTime.Now;

    /// <summary>
    /// 单次执行的行数硬上限（数据集配置的 RowLimit 不能超过它）
    /// </summary>
    public int MaxRows { get; init; } = 50000;

    /// <summary>
    /// 跨租户最多一次查多少个租户（防止误选全部租户把库拖死）
    /// </summary>
    public int MaxTenants { get; init; } = 50;
}
