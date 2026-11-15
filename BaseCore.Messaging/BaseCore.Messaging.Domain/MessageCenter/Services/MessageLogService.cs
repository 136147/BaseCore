// MessageLogService.cs：发送日志：列表、人工重试、查看死信原文。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>消息发送日志服务。</summary>
public interface IMessageLogService
{
    /// <summary>分页查询（放日志管理）。</summary>
    Task<PagedRes<SysMessageLogOutDto>> ListAsync(SysMessageLogSearchDto search);

    /// <summary>把失败/死信行重新入队。</summary>
    Task<int> RetryAsync(List<decimal> ids);
}

/// <summary>消息发送日志服务实现。</summary>
public sealed class MessageLogService(ISqlSugarClient db, IOutboxPublisher outbox) : IMessageLogService
{
    private readonly ISqlSugarClient _db = db;
    private readonly IOutboxPublisher _outbox = outbox;

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageLogOutDto>> ListAsync(SysMessageLogSearchDto search)
    {
        search ??= new SysMessageLogSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 20 : search.PageSize;

        var query = string.IsNullOrWhiteSpace(search.TenantCode)
            ? _db.Queryable<SysMessageLog>()
            : DbScope.AllScopes(_db.Queryable<SysMessageLog>()).Where(x => x.TenantId == search.TenantCode);

        // 日志表只落 TemplateId；「模板编号 / 模板名称」是列表上算出来的列（DTO 字段），
        // 不能交给标准管线：.Where(search) 会按 SYS_MESSAGE_LOG 的真实列校验，未知列直接 400。
        // 这里先把这两列的列条件摘出来翻成模板 ID 集合，再自己拼 IN。
        var (templateCodeFilter, templateNameFilter) = TakeTemplateColumnFilters(search);
        if (templateCodeFilter is not null || templateNameFilter is not null)
        {
            var templateIds = await QueryTemplateIdsAsync(templateCodeFilter, templateNameFilter, matchAny: false);
            if (templateIds.Count == 0)
            {
                // 模板条件没命中任何模板：直接回空页，别把「不限制模板」当成筛选结果
                return new PagedRes<SysMessageLogOutDto>
                {
                    PageIndex = pageIndex,
                    PageSize = pageSize,
                    TotalCount = 0,
                    Datas = []
                };
            }

            query = query.Where(x => templateIds.Contains(x.TemplateId));
        }

        // 与「我的消息」同一套：模糊框那条没有真实列名，先摘出来自己拼 OR。
        // 按「发送人 / 接收人 / 模板编号 / 模板名称 / 错误信息」命中：
        // 模板那两列先按关键字回查模板 ID，再并进 OR。
        var keyword = search.TakeKeywordParam()
                      ?? (string.IsNullOrWhiteSpace(search.Keyword) ? null : search.Keyword.Trim());
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var keywordTemplateIds = await QueryTemplateIdsAsync(keyword, keyword, matchAny: true);
            query = keywordTemplateIds.Count == 0
                ? query.Where(x => (x.SenderName != null && x.SenderName.Contains(keyword))
                                   || (x.ReceiverName != null && x.ReceiverName.Contains(keyword))
                                   || (x.LastError != null && x.LastError.Contains(keyword)))
                : query.Where(x => (x.SenderName != null && x.SenderName.Contains(keyword))
                                   || (x.ReceiverName != null && x.ReceiverName.Contains(keyword))
                                   || (x.LastError != null && x.LastError.Contains(keyword))
                                   || keywordTemplateIds.Contains(x.TemplateId));
        }

        RefAsync<int> total = 0;
        var rows = await query
            .WhereIF(search.Status is not null, x => x.Status == search.Status)
            .WhereIF(search.Channel is not null, x => x.Channel == search.Channel)
            .WhereIF(search.ReceiverId is not null, x => x.ReceiverId == search.ReceiverId)
            .Where(search)
            .OrderByDescending(x => x.CreatedTime)
            .ToPageListAsync(pageIndex, pageSize, total);

        var result = rows.Adapt<List<SysMessageLogOutDto>>();
        var templates = await LoadTemplatesAsync(result);
        foreach (var row in result)
        {
            row.StatusText = MessageChannelNames.LogStatus(row.Status);
            row.ChannelText = MessageChannelNames.Of(row.Channel);
            var template = templates.GetValueOrDefault(row.TemplateId);
            // 模板编号优先；模板已删或没走模板时保留可读线索（#ID），别留一片空白
            row.TemplateCode = template.Code ?? (row.TemplateId > 0 ? $"#{row.TemplateId}" : string.Empty);
            row.TemplateName = template.Name ?? string.Empty;
            // 发送人为空 = 系统自动发送（按钮动作/定时任务/接口令牌）
            if (string.IsNullOrWhiteSpace(row.SenderName))
            {
                row.SenderName = "系统";
            }
        }

        var tenantNames = await MessageTenantScope.NamesAsync(_db, result.Select(x => x.TenantId));
        foreach (var row in result)
        {
            row.TenantName = tenantNames.Label(row.TenantId);
        }

        return new PagedRes<SysMessageLogOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = result
        };
    }

    /// <summary>
    /// 摘掉「模板编号 / 模板名称」这两列的列条件（它们不是日志表的真实列），
    /// 并清掉同名排序字段，否则标准管线会按 SYS_MESSAGE_LOG 的列校验直接 400。
    /// </summary>
    private static (string? TemplateCode, string? TemplateName) TakeTemplateColumnFilters(SysMessageLogSearchDto search)
    {
        var queryParams = search.QueryParams;
        if (queryParams?.FiledParams is null)
        {
            return (null, null);
        }

        string? templateCode = null;
        string? templateName = null;
        foreach (var item in queryParams.FiledParams)
        {
            var value = string.IsNullOrWhiteSpace(item.FiledValue) ? null : item.FiledValue.Trim();
            if (value is null)
            {
                continue;
            }

            if (IsTemplateColumn(item.FiledName) && string.Equals(item.FiledName?.Trim(), "templateCode", StringComparison.OrdinalIgnoreCase))
            {
                templateCode = value;
            }
            else if (IsTemplateColumn(item.FiledName))
            {
                templateName = value;
            }
        }

        queryParams.FiledParams.RemoveAll(x => IsTemplateColumn(x.FiledName));
        if (IsTemplateColumn(queryParams.SortField))
        {
            // 模板编号/名称不在日志表里，按它排序会让标准管线生成不存在的列；退回默认排序（创建时间倒序）
            queryParams.SortField = string.Empty;
            queryParams.SortTableAs = string.Empty;
        }

        return (templateCode, templateName);
    }

    /// <summary>列表上的「模板编号 / 模板名称」两列（DTO 字段，不是 SysMessageLog 的列）。</summary>
    private static bool IsTemplateColumn(string? field)
        => string.Equals(field?.Trim(), "templateCode", StringComparison.OrdinalIgnoreCase)
           || string.Equals(field?.Trim(), "templateName", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 按模板编号 / 名称回查模板 ID（含已删除模板：历史日志仍要能按当时的模板定位）。
    /// matchAny=true 用于关键字（编号或名称任一命中），false 用于列条件（两列都给时取交集）。
    /// </summary>
    private async Task<List<decimal>> QueryTemplateIdsAsync(string? templateCode, string? templateName, bool matchAny)
    {
        var query = _db.Queryable<SysMessageTemplate>().IgnoreAllFilters();
        if (matchAny)
        {
            var keyword = string.IsNullOrWhiteSpace(templateCode) ? templateName : templateCode;
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return [];
            }

            query = query.Where(x => (x.Code != null && x.Code.Contains(keyword))
                                     || (x.Name != null && x.Name.Contains(keyword)));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(templateCode))
            {
                query = query.Where(x => x.Code != null && x.Code.Contains(templateCode));
            }

            if (!string.IsNullOrWhiteSpace(templateName))
            {
                query = query.Where(x => x.Name != null && x.Name.Contains(templateName));
            }
        }

        // 模糊条件写得宽时可能命中很多模板；500 个 ID 足够筛出一页日志
        var templates = await query.OrderByDescending(x => x.Id).Take(500).ToListAsync();
        return templates.Select(x => x.Id).ToList();
    }

    /// <summary>按这一页用到的 TemplateId 批量回查编号/名称（含已删除模板，历史日志才能显示得出来）。</summary>
    private async Task<Dictionary<decimal, (string? Code, string? Name)>> LoadTemplatesAsync(List<SysMessageLogOutDto> rows)
    {
        var ids = rows.Where(x => x.TemplateId > 0).Select(x => x.TemplateId).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new();
        }

        var templates = await _db.Queryable<SysMessageTemplate>()
            .IgnoreAllFilters()
            .Where(x => ids.Contains(x.Id))
            .ToListAsync();

        return templates.ToDictionary(x => x.Id, x => ((string?)x.Code, (string?)x.Name));
    }

    /// <inheritdoc />
    public async Task<int> RetryAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return 0;
        }

        var rows = await _db.Queryable<SysMessageLog>()
            .Where(x => ids.Contains(x.Id)
                        && (x.Status == (int)MessageLogStatus.Failed || x.Status == (int)MessageLogStatus.Dead))
            .ToListAsync();
        if (rows.Count == 0)
        {
            return 0;
        }

        foreach (var row in rows)
        {
            row.Status = (int)MessageLogStatus.Pending;
            row.RetryCount = 0;
            row.LastError = string.Empty;
            row.NextRetryTime = null;
        }

        await _db.Updateable(rows).UpdateColumns(it => new { it.Status, it.RetryCount, it.LastError, it.NextRetryTime }).ExecuteCommandAsync();

        foreach (var group in rows.GroupBy(x => new { x.TenantId, x.Channel }))
        {
            var channel = (MessageChannelType)group.Key.Channel;
            var batch = new MessageChannelBatch
            {
                TenantId = group.Key.TenantId ?? string.Empty,
                Channel = group.Key.Channel,
                LogIds = group.Select(x => x.Id).ToList()
            };
            await _outbox.EnqueueAsync(MessageQueueNames.Of(channel), batch, MessageQueueNames.Exchange, MessageQueueNames.Of(channel));
        }

        return rows.Count;
    }
}

