using LogHelper;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表/看板分享：一个报表一条固定链接（令牌不变），匿名打开 <c>/s/{token}</c> 就能看。
/// </summary>
/// <remarks>
/// <para>为什么不再复用登录态或接口令牌：分享给的是「挂在电视上的那块屏」，没有账号，
/// 也不该为了看一张报表去建用户或发令牌。令牌只解析出报表 Id，不接受前端传编码或主键。</para>
/// <para>安全边界：拿到链接 = 能看这块屏（含它的数据）。所以只提供「创建 / 停用 / 重置」三个动作，
/// 令牌用 <see cref="RandomNumberGenerator"/> 现场生成，永不按报表编码派生（可猜）。</para>
/// <para>口径：分享页只套用<b>能判定</b>的行级规则（常量 / 参数）与列级规则（无权限码 ⇒ 受约束的列隐藏）；
/// 按登录用户取值的行规则（<c>userId</c>/<c>account</c>）在匿名场景判定不出来，带这类规则的报表
/// <b>不允许生成分享链接</b>（见 <see cref="GuardShareable"/>）。租户范围由分享记录上的 <c>TenantId</c> 固定。</para>
/// <para>有效期：新建默认 30 天（<see cref="SysReportShareDefaults.ExpiresDays"/>），到期自动打不开；
/// 要长期挂屏由管理员显式改成永不过期（<c>ExpiresDays=0</c>）。</para>
/// </remarks>
public class SysReportShareService(ISqlSugarClient Db, ISysReportService Reports, IReportRunner Runner)
    : ISysReportShareService, ITransient
{
    /// <summary>令牌随机字节数（24 字节 → 32 个 url-safe 字符，够用且链接不长）</summary>
    private const int TokenBytes = 24;

    /// <summary>没配 <c>ReportHost:PublicUrl</c> 时的默认站点地址（与 ReportHost 宿主默认端口一致）</summary>
    private const string DefaultReportHostUrl = "http://127.0.0.1:5499";

    /// <summary>
    /// 取（没有就创建）报表的固定分享链接
    /// </summary>
    /// <param name="reportId">报表主键</param>
    /// <param name="expiresDays">有效天数（新建时写进 <c>ExpiresTime</c>；0 = 永不过期）</param>
    public async Task<SysReportShareOutDto> EnsureAsync(decimal reportId, int expiresDays = SysReportShareDefaults.ExpiresDays)
    {
        var report = await RequireReportAsync(reportId);
        GuardShareable(report);
        var share = await Db.Queryable<SysReportShare>()
            .WithTenant()
            .NotDel()
            .Where(x => x.ReportId == reportId)
            .FirstAsync();

        if (share is null)
        {
            share = new SysReportShare
            {
                Id = YitIdHelper.NextId(),
                ReportId = reportId,
                Token = NewToken(),
                IsEnabled = true,
                IsDeleted = false,
                TenantId = CurrentTenant(),
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = DateTime.Now,
                ExpiresTime = ComputeExpiry(expiresDays)
            };
            await Db.Insertable(share).ExecuteCommandAsync();
        }

        return ToDto(share, report);
    }

    /// <summary>
    /// 改有效期（<c>0</c> = 永不过期；令牌不变，老链接继续可用或多活几年）
    /// </summary>
    public async Task<SysReportShareOutDto> SetExpiryAsync(decimal reportId, int expiresDays)
    {
        var report = await RequireReportAsync(reportId);
        var share = await Db.Queryable<SysReportShare>()
            .WithTenant()
            .NotDel()
            .Where(x => x.ReportId == reportId)
            .FirstAsync()
            ?? throw new InvalidOperationException("该报表还没有分享链接：请先点「分享」生成。");

        var expires = ComputeExpiry(expiresDays);
        await Db.Updateable<SysReportShare>()
            .SetColumns(x => new SysReportShare { ExpiresTime = expires, UpdatedTime = DateTime.Now })
            .Where(x => x.Id == share.Id)
            .ExecuteCommandAsync();

        share.ExpiresTime = expires;
        return ToDto(share, report);
    }

    /// <summary>
    /// 停用 / 启用（链接不变，停用后打开提示「分享已停用」）
    /// </summary>
    public async Task<SysReportShareOutDto> SetEnabledAsync(decimal reportId, bool enabled)
    {
        var report = await RequireReportAsync(reportId);
        var share = await Db.Queryable<SysReportShare>()
            .WithTenant()
            .NotDel()
            .Where(x => x.ReportId == reportId)
            .FirstAsync()
            ?? throw new InvalidOperationException("该报表还没有分享链接：请先点「分享」生成。");

        await Db.Updateable<SysReportShare>()
            .SetColumns(x => new SysReportShare { IsEnabled = enabled, UpdatedTime = DateTime.Now })
            .Where(x => x.Id == share.Id)
            .ExecuteCommandAsync();

        share.IsEnabled = enabled;
        return ToDto(share, report);
    }

    /// <summary>
    /// 重置令牌（老链接立即失效；停用状态保持不变）
    /// </summary>
    public async Task<SysReportShareOutDto> ResetAsync(decimal reportId)
    {
        var report = await RequireReportAsync(reportId);
        var share = await Db.Queryable<SysReportShare>()
            .WithTenant()
            .NotDel()
            .Where(x => x.ReportId == reportId)
            .FirstAsync()
            ?? throw new InvalidOperationException("该报表还没有分享链接：请先点「分享」生成。");

        var token = NewToken();
        await Db.Updateable<SysReportShare>()
            .SetColumns(x => new SysReportShare { Token = token, UpdatedTime = DateTime.Now })
            .Where(x => x.Id == share.Id)
            .ExecuteCommandAsync();

        share.Token = token;
        return ToDto(share, report);
    }

    /// <summary>
    /// 匿名运行报表（大屏页首屏数据 + 报表定义）
    /// </summary>
    public async Task<ReportShareRunResult> RunAsync(ReportShareRunRequest request)
    {
        var share = await FindShareAsync(request?.Token);
        if (share is null)
        {
            return new ReportShareRunResult { Ok = false, Message = "分享链接无效或已被删除。" };
        }

        if (!share.IsEnabled)
        {
            return new ReportShareRunResult { Ok = false, Message = "分享链接已停用，请联系管理员重新开启。" };
        }

        // 过期与停用是两件事：停用是人工关，过期是「发出去的链接自己到期」，提示要能区分
        var expired = ExpiryProblem(share, DateTime.Now);
        if (expired is not null)
        {
            return new ReportShareRunResult { Ok = false, Message = expired };
        }

        var report = await Db.Queryable<SysReport>()
            .IgnoreAllFilters()
            .Where(x => x.Id == share.ReportId && x.TenantId == share.TenantId && !x.IsDeleted)
            .FirstAsync();

        if (report is null)
        {
            return new ReportShareRunResult { Ok = false, Message = "报表不存在或已删除。" };
        }

        var run = await Reports.RunSharedAsync(report.Id, share.TenantId, new ReportRunRequest
        {
            Params = request!.Params ?? [],
            All = request.All,
            PageIndex = request.PageIndex,
            PageSize = request.PageSize
        });

        await TouchAsync(share.Id);

        return new ReportShareRunResult
        {
            Ok = run.Ok,
            Message = run.Message,
            Report = ToReportDto(report),
            Result = run
        };
    }

    /// <summary>
    /// 匿名运行画布组件绑定的数据集（看板里表格/图表组件各自取数）
    /// </summary>
    public async Task<ReportShareDatasetResult> RunDatasetAsync(ReportShareDatasetRequest request)
    {
        var share = await FindShareAsync(request?.Token);
        if (share is null)
        {
            return new ReportShareDatasetResult { Ok = false, Message = "分享链接无效或已被删除。" };
        }

        if (!share.IsEnabled)
        {
            return new ReportShareDatasetResult { Ok = false, Message = "分享链接已停用，请联系管理员重新开启。" };
        }

        var expired = ExpiryProblem(share, DateTime.Now);
        if (expired is not null)
        {
            return new ReportShareDatasetResult { Ok = false, Message = expired };
        }

        var code = request!.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            return new ReportShareDatasetResult { Ok = false, Message = "缺少数据集编码。" };
        }

        // 分享的范围是「这个报表」，不是「这个租户」：只放行报表主数据集与画布组件实际引用的数据集，
        // 否则拿到任意一条分享链接的人就能把同租户所有数据集（含敏感表）按编码逐个取出来。
        var report = await Db.Queryable<SysReport>()
            .IgnoreAllFilters()
            .Where(x => x.Id == share.ReportId && x.TenantId == share.TenantId && !x.IsDeleted)
            .FirstAsync();

        if (report is null)
        {
            return new ReportShareDatasetResult { Ok = false, Message = "报表不存在或已删除。" };
        }

        var allowed = await AllowedDatasetCodesAsync(report);
        if (!allowed.Contains(code))
        {
            return new ReportShareDatasetResult { Ok = false, Message = $"数据集「{code}」不在这个报表的范围内。" };
        }

        var dataset = await Db.Queryable<SysReportDataset>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && x.TenantId == share.TenantId && !x.IsDeleted)
            .FirstAsync();

        if (dataset is null)
        {
            return new ReportShareDatasetResult { Ok = false, Message = $"数据集「{code}」不存在或已删除。" };
        }

        if (!dataset.IsEnabled)
        {
            return new ReportShareDatasetResult { Ok = false, Message = $"数据集「{dataset.Name}」已停用。" };
        }

        var result = await Runner.ExecuteAsync(dataset, new ReportRunRequest
        {
            DatasetId = dataset.Id,
            All = true,
            PageIndex = 1,
            PageSize = 0
        }, ReportRunContextFactory.CreateForTenant(share.TenantId));

        return new ReportShareDatasetResult { Ok = result.Ok, Message = result.Message, Result = result };
    }

    /// <summary>
    /// 这个分享能看到的数据集编码：报表主数据集 + 画布组件里 <c>props.datasetCode</c> 引用的
    /// </summary>
    private async Task<HashSet<string>> AllowedDatasetCodesAsync(SysReport report)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (report.DatasetId > 0)
        {
            var main = await Db.Queryable<SysReportDataset>()
                .IgnoreAllFilters()
                .Where(x => x.Id == report.DatasetId && x.TenantId == report.TenantId && !x.IsDeleted)
                .Select(x => x.Code)
                .FirstAsync();
            if (!string.IsNullOrWhiteSpace(main))
            {
                codes.Add(main.Trim());
            }
        }

        CollectDatasetCodes(report.CanvasDef, codes);
        return codes;
    }

    /// <summary>从画布 JSON 里收集所有 <c>datasetCode</c>（组件 props 里绑定的数据集编码）</summary>
    private static void CollectDatasetCodes(string? json, HashSet<string> codes)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            WalkDatasetCodes(document.RootElement, codes);
        }
        catch (JsonException)
        {
            // 画布 JSON 坏了：只按主数据集放行（宁可少给，不整租户放开）
        }
    }

    private static void WalkDatasetCodes(JsonElement element, HashSet<string> codes)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.NameEquals("datasetCode") && property.Value.ValueKind == JsonValueKind.String)
                    {
                        var code = property.Value.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(code))
                        {
                            codes.Add(code);
                        }

                        continue;
                    }

                    WalkDatasetCodes(property.Value, codes);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    WalkDatasetCodes(item, codes);
                }

                break;
        }
    }

    /// <summary>带「按登录用户」行规则的报表不能匿名分享：判定不出来，放开等于整表公开</summary>
    private static void GuardShareable(SysReport report)
    {
        if (ReportScope.HasIdentityRowRule(report))
        {
            throw new InvalidOperationException(
                "该报表的行级权限规则按登录用户过滤（userId/account），匿名分享会失去过滤依据；"
                + "请改用常量或参数规则（或去掉规则）后再生成分享链接。");
        }
    }

    /// <summary>有效天数 → 过期时间（<c>0</c> = 永不过期；上限 <see cref="SysReportShareDefaults.MaxExpiresDays"/>）</summary>
    private static DateTime? ComputeExpiry(int days)
    {
        if (days <= 0)
        {
            return null;
        }

        var clamped = Math.Min(days, SysReportShareDefaults.MaxExpiresDays);
        return DateTime.Now.AddDays(clamped);
    }

    /// <summary>过期提示（未过期返回 null）</summary>
    private static string? ExpiryProblem(SysReportShare share, DateTime now)
        => share.ExpiresTime is { } expires && expires <= now
            ? $"分享链接已于 {expires:yyyy-MM-dd HH:mm} 过期，请联系管理员续期或重新生成。"
            : null;

    /// <summary>按令牌找分享记录（匿名入口：没有租户上下文，必须 IgnoreAllFilters + 显式软删条件）</summary>
    private async Task<SysReportShare?> FindShareAsync(string? token)
    {
        var value = token?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return await Db.Queryable<SysReportShare>()
            .IgnoreAllFilters()
            .Where(x => x.Token == value && !x.IsDeleted)
            .FirstAsync();
    }

    /// <summary>报表必须属于当前租户（管理端入口有登录态，靠 WithTenant 兜住越权）</summary>
    private async Task<SysReport> RequireReportAsync(decimal reportId)
    {
        if (reportId <= 0)
        {
            throw new InvalidOperationException("缺少报表主键。");
        }

        var report = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == reportId)
            .FirstAsync()
            ?? throw new InvalidOperationException("报表不存在，或者不属于当前租户。");

        return report;
    }

    /// <summary>记一次访问（只在真正跑报表时累加，打开一个失效链接不算）</summary>
    private async Task TouchAsync(decimal shareId)
    {
        try
        {
            await Db.Updateable<SysReportShare>()
                .SetColumns(x => new SysReportShare
                {
                    AccessCount = x.AccessCount + 1,
                    LastAccessTime = DateTime.Now
                })
                .Where(x => x.Id == shareId)
                .ExecuteCommandAsync();
        }
        catch (Exception ex)
        {
            // 计数失败不影响看数据（并发写同一行在部分库上会报错）
            LogSaveHelper.LogSaveError(ex, "[降级] 分享链接访问计数失败");
        }
    }

    /// <summary>当前数据租户（基础数据页会带 X-Act-Tenant，归属优先取它）</summary>
    private static string CurrentTenant()
    {
        var act = HttpContextHelper.DataTenantId;
        return string.IsNullOrWhiteSpace(act) ? HttpContextHelper.TenantId : act;
    }

    /// <summary>生成 url-safe 随机令牌</summary>
    private static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>分享地址 = 报表服务站点 + /s/{token}（站点取 ReportHost:PublicUrl，与发布菜单里的地址同一个口径）</summary>
    private static string BuildUrl(string token)
    {
        var baseUrl = (App.Configuration["ReportHost:PublicUrl"] ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            baseUrl = DefaultReportHostUrl;
        }

        return baseUrl.TrimEnd('/') + "/s/" + token;
    }

    private static SysReportShareOutDto ToDto(SysReportShare share, SysReport report) => new()
    {
        ReportId = share.ReportId,
        ReportCode = report.Code,
        ReportName = report.Name,
        LayoutMode = report.LayoutMode,
        Token = share.Token,
        Url = BuildUrl(share.Token),
        Enabled = share.IsEnabled,
        AccessCount = share.AccessCount,
        LastAccessTime = share.LastAccessTime,
        ExpiresTime = share.ExpiresTime,
        Expired = share.ExpiresTime is { } expires && expires <= DateTime.Now,
        RemainingDays = share.ExpiresTime is { } end
            ? (int)Math.Ceiling((end - DateTime.Now).TotalDays)
            : null
    };

    /// <summary>
    /// 匿名页只要渲染用的字段：行列权限规则、跨租户开关、打印模板这些都不下发
    /// </summary>
    private static SysReportShareReportDto ToReportDto(SysReport report) => new()
    {
        Id = report.Id,
        Code = report.Code,
        Name = report.Name,
        Category = report.Category,
        LayoutMode = report.LayoutMode,
        ColumnDef = report.ColumnDef,
        CanvasDef = report.CanvasDef,
        ChartDef = report.ChartDef,
        PageSize = report.PageSize
    };
}

/// <summary>
/// 报表分享服务契约（固定链接的创建 / 停用 / 重置 + 匿名运行）
/// </summary>
public interface ISysReportShareService
{
    /// <summary>取（没有就创建）报表的固定分享链接</summary>
    Task<SysReportShareOutDto> EnsureAsync(decimal reportId, int expiresDays = SysReportShareDefaults.ExpiresDays);

    /// <summary>改有效期（<c>0</c> = 永不过期）</summary>
    Task<SysReportShareOutDto> SetExpiryAsync(decimal reportId, int expiresDays);

    /// <summary>停用 / 启用</summary>
    Task<SysReportShareOutDto> SetEnabledAsync(decimal reportId, bool enabled);

    /// <summary>重置令牌（老链接失效）</summary>
    Task<SysReportShareOutDto> ResetAsync(decimal reportId);

    /// <summary>匿名运行报表</summary>
    Task<ReportShareRunResult> RunAsync(ReportShareRunRequest request);

    /// <summary>匿名运行画布组件的数据集</summary>
    Task<ReportShareDatasetResult> RunDatasetAsync(ReportShareDatasetRequest request);
}
