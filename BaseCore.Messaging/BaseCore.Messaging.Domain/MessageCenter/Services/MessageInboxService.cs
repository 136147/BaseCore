// MessageInboxService.cs：站内消息收件箱：按用户查询、未读数、已读、批量删除。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>站内消息服务（当前登录用户自己的消息）。</summary>
public interface IMessageInboxService
{
    /// <summary>我的消息分页。</summary>
    Task<PagedRes<SysMessageOutDto>> ListAsync(SysMessageSearchDto search);

    /// <summary>未读数。</summary>
    Task<int> UnreadCountAsync();

    /// <summary>标记已读。</summary>
    Task MarkReadAsync(List<decimal> ids);

    /// <summary>全部已读。</summary>
    Task MarkAllReadAsync();

    /// <summary>删除（软删）。</summary>
    Task DelAsync(List<decimal> ids);
}

/// <summary>站内消息服务实现：所有查询都限定当前登录用户。</summary>
public sealed class MessageInboxService(ISqlSugarClient db) : IMessageInboxService
{
    private readonly ISqlSugarClient _db = db;

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageOutDto>> ListAsync(SysMessageSearchDto search)
    {
        search ??= new SysMessageSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 20 : search.PageSize;
        var userId = HttpContextHelper.UserId;

        // 网格发来的是 pageIndex/pageSize/queryParams（filedParams + 排序）：
        // 模糊框那一条只标 isKeyword 没有真实列名，先摘出来自己拼 OR，其余条件（状态/主题/渠道…）
        // 交给标准管线收口，否则「状态/阅读状态」这类补出来的查询行条件永远是死的。
        var keyword = search.TakeKeywordParam()
                      ?? (string.IsNullOrWhiteSpace(search.Keyword) ? null : search.Keyword.Trim());

        var query = _db.Queryable<SysMessage>().Where(x => x.ReceiverId == userId);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = query.Where(x => x.Title.Contains(keyword)
                                     || (x.Content != null && x.Content.Contains(keyword)));
        }

        RefAsync<int> total = 0;
        var rows = await query
            .WhereIF(search.IsRead is not null, x => x.IsRead == search.IsRead)
            // 表头查询行/排序由标准管线接：filedParams 里的列必须是实体真实可写列。
            .Where(search)
            .OrderByDescending(x => x.CreatedTime)
            .ToPageListAsync(pageIndex, pageSize, total);

        var list = rows.Adapt<List<SysMessageOutDto>>();
        // 发送人为空 = 系统自动发送（按钮动作触发、定时任务、接口令牌调用），列表统一显示「系统」。
        foreach (var row in list.Where(x => string.IsNullOrWhiteSpace(x.SenderName)))
        {
            row.SenderName = "系统";
        }

        return new PagedRes<SysMessageOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = list
        };
    }

    /// <inheritdoc />
    public Task<int> UnreadCountAsync()
        => _db.Queryable<SysMessage>()
            .Where(x => x.ReceiverId == HttpContextHelper.UserId && !x.IsRead)
            .CountAsync();

    /// <inheritdoc />
    public async Task MarkReadAsync(List<decimal> ids)
    {
        var userId = HttpContextHelper.UserId;
        var query = _db.Queryable<SysMessage>().Where(x => x.ReceiverId == userId && !x.IsRead);
        if (ids is { Count: > 0 })
        {
            query = query.Where(x => ids.Contains(x.Id));
        }

        var messages = await query.ToListAsync();
        if (messages.Count == 0)
        {
            return;
        }

        var now = DateTime.Now;
        foreach (var message in messages)
        {
            message.IsRead = true;
            message.ReadTime = now;
        }

        await _db.Updateable(messages).UpdateColumns(it => new { it.IsRead, it.ReadTime }).ExecuteCommandAsync();
    }

    /// <inheritdoc />
    public Task MarkAllReadAsync() => MarkReadAsync([]);

    /// <inheritdoc />
    public async Task DelAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return;
        }

        await _db.Updateable<SysMessage>()
            .SetColumns(it => new SysMessage { IsDeleted = true })
            .Where(it => ids.Contains(it.Id) && it.ReceiverId == HttpContextHelper.UserId)
            .ExecuteCommandAsync();
    }
}

