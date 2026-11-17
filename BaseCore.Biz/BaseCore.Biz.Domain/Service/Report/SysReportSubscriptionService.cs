using BaseCore.Files.Domain;
using LogHelper;
using Quartz;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表订阅服务：定时快照 + 立即执行 + 执行日志
/// </summary>
/// <remarks>
/// 快照统一生成 CSV（UTF-8 BOM，Excel 可直接打开）并存到文件服务，
/// 订阅日志记录文件 Key，界面可下载最近一次快照；
/// 邮件/企业微信推送留待消息中心通道接入后在此处补发送。
/// </remarks>
public interface ISysReportSubscriptionService
    : IBaseServiceT<SysReportSubscription, SysReportSubscriptionSaveDto, SysReportSubscriptionOutDto, SysReportSubscriptionSearchDto>
{
    /// <summary>立即执行一次（手动触发）</summary>
    Task<ReportSubscriptionRunResult> RunNowAsync(decimal id);

    /// <summary>执行所有到期的订阅（后台任务每轮调用），返回执行条数</summary>
    Task<int> RunDueAsync(CancellationToken cancellationToken = default);

    /// <summary>执行日志分页</summary>
    Task<PagedRes<SysReportSubscriptionLogOutDto>> GetLogsAsync(SysReportSubscriptionLogSearchDto search);

    /// <summary>下载最近一次成功生成的快照文件</summary>
    Task<(byte[]? Bytes, string? FileName, string? Error)> DownloadLatestAsync(decimal subscriptionId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class SysReportSubscriptionService(IReportRunner runner, IFileService files)
    : BaseServiceT<SysReportSubscription, SysReportSubscriptionSaveDto, SysReportSubscriptionOutDto, SysReportSubscriptionSearchDto>,
      ISysReportSubscriptionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>订阅是主数据，不按组织数据范围过滤（租户隔离仍由全局过滤器保证）</summary>
    protected override bool IgnoreDataScope => true;

    protected override async Task<(bool, string)> AddCheckBefore(SysReportSubscriptionSaveDto data)
    {
        var error = await NormalizeAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var alive = await Db.Queryable<SysReportSubscription>().NotDel().Where(x => x.Code == data.Code).AnyAsync();
        if (alive)
        {
            return (false, $"订阅编码 {data.Code} 已存在！");
        }

        var removed = await Db.Queryable<SysReportSubscription>()
            .Where(x => x.Code == data.Code && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            CopyTo(removed, data);
            removed.IsDeleted = false;
            if (string.IsNullOrWhiteSpace(removed.TenantId))
            {
                removed.TenantId = HttpContextHelper.TenantId;
            }

            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"订阅编码 {data.Code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysReportSubscriptionSaveDto data)
    {
        var error = await NormalizeAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var currentCode = await Db.Queryable<SysReportSubscription>().NotDel()
            .Where(x => x.Id == data.Id).Select(x => x.Code).FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<SysReportSubscription>().NotDel().Where(x => x.Code == data.Code).AnyAsync();
        return duplicated ? (false, $"订阅编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    public override async Task<PagedRes<SysReportSubscriptionOutDto>> GetPageListAsync(
        SysReportSubscriptionSearchDto data, bool retCount = true)
    {
        var page = await Db.Queryable<SysReportSubscription>()
            .NotDel()
            .Where(data)
            .WhereIF(data.ReportId.HasValue, x => x.ReportId == data.ReportId!.Value)
            .Select(x => new SysReportSubscriptionOutDto { Id = x.Id }, true)
            .ToPageListAsync(data, retCount);

        await FillReportNamesAsync(page.Datas);
        return page;
    }

    public override async Task<SysReportSubscriptionOutDto> GetByIdAsync(decimal id)
    {
        var item = await base.GetByIdAsync(id);
        if (item is not null)
        {
            await FillReportNamesAsync([item]);
        }

        return item!;
    }

    private async Task FillReportNamesAsync(List<SysReportSubscriptionOutDto>? items)
    {
        if (items is null || items.Count == 0)
        {
            return;
        }

        var ids = items.Select(x => x.ReportId).Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var names = await Db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToListAsync();
        var map = names.ToDictionary(x => x.Id, x => x.Name);
        foreach (var item in items)
        {
            item.ReportName = map.TryGetValue(item.ReportId, out var name) ? name : null;
        }
    }

    public async Task<ReportSubscriptionRunResult> RunNowAsync(decimal id)
    {
        var subscription = await Db.Queryable<SysReportSubscription>().NotDel().Where(x => x.Id == id).FirstAsync();
        if (subscription is null)
        {
            return new ReportSubscriptionRunResult { Ok = false, Message = "订阅不存在，或者不属于当前租户。" };
        }

        return await ExecuteAsync(subscription, triggerType: 1, advanceNextRunTime: false);
    }

    public async Task<int> RunDueAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        var due = await Db.Queryable<SysReportSubscription>()
            .NotDel()
            .Where(x => x.IsEnabled && x.NextRunTime != null && x.NextRunTime <= now)
            .OrderBy(x => x.NextRunTime)
            .Take(20)
            .ToListAsync(cancellationToken);

        var executed = 0;
        foreach (var subscription in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ExecuteAsync(subscription, triggerType: 0, advanceNextRunTime: true, cancellationToken);
            executed++;
        }

        return executed;
    }

    /// <summary>
    /// 执行一次订阅：跑报表 → 生成 CSV → 存文件服务 → 写日志 → 推进下次执行时间
    /// </summary>
    private async Task<ReportSubscriptionRunResult> ExecuteAsync(
        SysReportSubscription subscription, int triggerType, bool advanceNextRunTime,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var runTime = DateTime.Now;
        var result = new ReportSubscriptionRunResult { Ok = false };
        string? fileKey = null;
        string? fileName = null;
        SysReport? report = null;
        var rowCount = 0;

        try
        {
            report = await Db.Queryable<SysReport>().NotDel().Where(x => x.Id == subscription.ReportId).FirstAsync();
            if (report is null)
            {
                throw new InvalidOperationException("报表不存在或已删除。");
            }

            var dataset = await Db.Queryable<SysReportDataset>().NotDel().Where(x => x.Id == report.DatasetId).FirstAsync();
            if (dataset is null)
            {
                throw new InvalidOperationException("报表引用的数据集不存在或已删除。");
            }

            var tenantIds = SplitTenantIds(subscription.TenantIds);
            var request = new ReportRunRequest
            {
                DatasetId = dataset.Id,
                ReportId = report.Id,
                Params = ParseParams(subscription.Params),
                TenantIds = tenantIds.Count > 0 ? tenantIds : null,
                All = true
            };

            var context = new ReportQueryContext
            {
                TenantId = subscription.TenantId ?? string.Empty,
                IsPlatform = string.Equals(subscription.TenantId, RuntimeSettingHelper.PlatformScope, StringComparison.OrdinalIgnoreCase),
                AllowCrossTenant = tenantIds.Count > 0,
                TenantIds = tenantIds,
                UserId = 0,
                Account = "report-subscription",
                Now = runTime
            };

            var data = await runner.ExecuteAsync(dataset, request, context, cancellationToken);
            if (!data.Ok)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(data.Message) ? "报表执行失败。" : data.Message);
            }

            rowCount = data.Rows.Count;
            var csv = BuildCsv(data);
            fileName = $"{report.Code}_{runTime:yyyyMMdd_HHmmss}.csv";
            using var stream = new MemoryStream(csv);
            var uploaded = await files.UploadAsync(stream, fileName, "text/csv", "report-subscription", subscription.Code,
                isPublic: false, provider: null, cancellationToken: cancellationToken);
            fileKey = uploaded.FileKey;

            result.Ok = true;
            result.Message = $"已生成快照 {fileName}（{rowCount} 行）。";
            result.FileName = fileName;
            result.RowCount = rowCount;
        }
        catch (Exception exception)
        {
            result.Ok = false;
            result.Message = "执行订阅失败：" + exception.Message;
        }

        stopwatch.Stop();
        result.DurationMs = stopwatch.ElapsedMilliseconds;
        result.RowCount = rowCount;

        try
        {
            // 快照推送放在写日志之前：推送结果要一起落进「上次说明」与执行记录，
            // 但推送失败不改变本次执行结果（快照本身已经生成）。
            if (result.Ok && report is not null && !string.IsNullOrWhiteSpace(subscription.Recipients))
            {
                var push = await ReportSubscriptionPush.SendAsync(subscription, report, result, fileKey, fileName, cancellationToken);
                result.Message = push.Error is null
                    ? Truncate(result.Message + $"；已推送 {push.Ok} 个地址。", 500)
                    : Truncate(result.Message + $"；推送成功 {push.Ok}、失败 {push.Failed}：{push.Error}", 500);
            }

            await WriteLogAsync(subscription, triggerType, runTime, result, fileKey, fileName);
            await AdvanceAsync(subscription, runTime, result, advanceNextRunTime);
        }
        catch (Exception exception)
        {
            LogSaveHelper.LogSaveError(exception, $"[报表订阅] 写执行记录失败：{subscription.Code}");
        }

        return result;
    }

    private async Task WriteLogAsync(SysReportSubscription subscription, int triggerType, DateTime runTime,
        ReportSubscriptionRunResult result, string? fileKey, string? fileName)
    {
        var log = new SysReportSubscriptionLog
        {
            Id = YitIdHelper.NextId(),
            TenantId = subscription.TenantId,
            SubscriptionId = subscription.Id,
            SubscriptionCode = subscription.Code,
            ReportId = subscription.ReportId,
            ReportName = subscription.Subject,
            RunTime = runTime,
            TriggerType = triggerType,
            Ok = result.Ok,
            Message = Truncate(result.Message, 500),
            RowCount = result.RowCount,
            DurationMs = result.DurationMs,
            FileKey = fileKey,
            FileName = fileName,
            IsEnabled = true,
            IsDeleted = false,
            CreatedTime = runTime
        };

        await Db.Insertable(log).ExecuteCommandAsync();
    }

    private async Task AdvanceAsync(SysReportSubscription subscription, DateTime runTime,
        ReportSubscriptionRunResult result, bool advanceNextRunTime)
    {
        var next = subscription.NextRunTime;
        if (advanceNextRunTime)
        {
            var cron = new CronExpression(subscription.Cron);
            next = cron.GetNextValidTimeAfter(runTime)?.LocalDateTime;
        }

        var status = result.Ok ? 0 : 1;
        var message = Truncate(result.Message, 500);
        await DbNow.Updateable<SysReportSubscription>()
            .SetColumns(x => new SysReportSubscription
            {
                LastRunTime = runTime,
                LastStatus = status,
                LastMessage = message,
                RunCount = x.RunCount + 1,
                NextRunTime = next,
                UpdatedTime = runTime
            })
            .Where(x => x.Id == subscription.Id)
            .ExecuteCommandAsync();
    }

    public async Task<PagedRes<SysReportSubscriptionLogOutDto>> GetLogsAsync(SysReportSubscriptionLogSearchDto search)
    {
        return await Db.Queryable<SysReportSubscriptionLog>()
            .WhereIF(search.SubscriptionId.HasValue, x => x.SubscriptionId == search.SubscriptionId!.Value)
            .WhereIF(search.OnlyFailed == true, x => !x.Ok)
            .OrderBy(x => x.RunTime, OrderByType.Desc)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .Select(x => new SysReportSubscriptionLogOutDto { Id = x.Id }, true)
            .ToPageListAsync(search);
    }

    public async Task<(byte[]? Bytes, string? FileName, string? Error)> DownloadLatestAsync(
        decimal subscriptionId, CancellationToken cancellationToken = default)
    {
        var log = await Db.Queryable<SysReportSubscriptionLog>()
            .Where(x => x.SubscriptionId == subscriptionId && x.Ok && x.FileKey != null)
            .OrderBy(x => x.RunTime, OrderByType.Desc)
            .FirstAsync(cancellationToken);

        if (log is null || string.IsNullOrWhiteSpace(log.FileKey))
        {
            return (null, null, "该订阅还没有可下载的快照：先点「立即运行」生成一次。");
        }

        var file = await files.DownloadByKeyAsync(log.FileKey, cancellationToken);
        if (file is null)
        {
            return (null, null, "快照文件不存在或已被清理。");
        }

        using var stream = file.Value.Stream;
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return (buffer.ToArray(), log.FileName ?? file.Value.File.FileKey, null);
    }

    /// <summary>
    /// 保存前规范化：编码/名称长度、Cron 合法、报表存在、参数 JSON、下次执行时间
    /// </summary>
    private async Task<string> NormalizeAsync(SysReportSubscriptionSaveDto data)
    {
        data.Code = data.Code?.Trim();
        data.Name = data.Name?.Trim();
        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "订阅编码不能为空。";
        }

        if (data.Code.Length > 20)
        {
            return "订阅编码不能超过 20 个字符。";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "订阅名称不能为空。";
        }

        if (data.Name.Length > 20)
        {
            return "订阅名称不能超过 20 个字符（数据库列宽 20）。";
        }

        data.Cron = data.Cron?.Trim() ?? string.Empty;
        if (!CronExpression.IsValidExpression(data.Cron))
        {
            return $"Cron 表达式不合法：{data.Cron}（Quartz 格式，例如 0 0 8 * * ? 表示每天 8 点）。";
        }

        if (data.ReportId <= 0)
        {
            return "请选择要订阅的报表。";
        }

        var report = await Db.Queryable<SysReport>().WithTenant().NotDel()
            .Where(x => x.Id == data.ReportId).FirstAsync();
        if (report is null)
        {
            return "报表不存在，或者不属于当前租户。";
        }

        if (!string.IsNullOrWhiteSpace(data.Params))
        {
            try
            {
                using var _ = JsonDocument.Parse(data.Params);
            }
            catch (JsonException)
            {
                return "运行参数必须是合法的 JSON 对象（形如 {\"参数名\":\"值\"}）。";
            }
        }

        if (!string.IsNullOrWhiteSpace(data.TenantIds))
        {
            if (!HttpContextHelper.IsPlatformUser)
            {
                return "只有平台账号可以配置跨租户订阅。";
            }

            if (!report.CrossTenant)
            {
                return "该报表未开启跨租户，不能按租户范围订阅。";
            }

            data.TenantIds = string.Join(",", SplitTenantIds(data.TenantIds));
        }

        data.Subject = string.IsNullOrWhiteSpace(data.Subject) ? report.Name : data.Subject.Trim();
        data.NextRunTime = new CronExpression(data.Cron).GetNextValidTimeAfter(DateTime.Now)?.LocalDateTime;
        return string.Empty;
    }

    private static Dictionary<string, string?> ParseParams(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string?>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> SplitTenantIds(string? tenantIds)
    {
        if (string.IsNullOrWhiteSpace(tenantIds))
        {
            return [];
        }

        return tenantIds
            .Split([',', '，', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static byte[] BuildCsv(ReportRunResult result)
    {
        var builder = new StringBuilder();
        builder.Append('\uFEFF');
        builder.AppendLine(string.Join(",", result.Columns.Select(column => Escape(column.Label ?? column.Field))));
        foreach (var row in result.Rows)
        {
            builder.AppendLine(string.Join(",", row.Select(value => Escape(FormatValue(value)))));
        }

        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss"),
        DateOnly dateOnly => dateOnly.ToString("yyyy-MM-dd"),
        bool boolean => boolean ? "是" : "否",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? "\"" + text.Replace("\"", "\"\"") + "\""
            : text;
    }

    private static string? Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) || value.Length <= max ? value : value[..max];

    private static void CopyTo(SysReportSubscription row, SysReportSubscriptionSaveDto data)
    {
        row.ReportId = data.ReportId;
        row.Cron = data.Cron;
        row.Params = data.Params;
        row.TenantIds = data.TenantIds;
        row.Recipients = data.Recipients;
        row.Subject = data.Subject;
        row.NextRunTime = data.NextRunTime;
        row.Remark = data.Remark;
        row.IsEnabled = data.IsEnabled;
    }
}
