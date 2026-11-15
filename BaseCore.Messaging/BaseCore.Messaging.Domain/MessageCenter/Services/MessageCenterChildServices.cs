using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;

namespace BaseCore.Messaging.Domain;

/// <summary>消息模板的按钮动作（子表）只读查询服务：给主子表页面的下半部分用。</summary>
public interface IMessageTemplateActionService
{
    /// <summary>分页查询（按模板 ID 过滤，网格的固定过滤条件走标准管线）。</summary>
    Task<PagedRes<SysMessageTemplateActionOutDto>> ListAsync(SysMessageTemplateActionSearchDto search);

    /// <summary>某个模板的全部按钮动作（按配置顺序）。</summary>
    Task<List<SysMessageTemplateActionOutDto>> AllAsync(decimal templateId);
}

/// <summary>消息模板的按钮动作（子表）只读查询实现。</summary>
public sealed class MessageTemplateActionService(ISqlSugarClient db) : IMessageTemplateActionService
{
    private readonly ISqlSugarClient _db = db;

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageTemplateActionOutDto>> ListAsync(SysMessageTemplateActionSearchDto search)
    {
        search ??= new SysMessageTemplateActionSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 15 : search.PageSize;

        RefAsync<int> total = 0;
        var rows = await _db.Queryable<SysMessageTemplateAction>()
            .Where(x => !x.IsDeleted)
            .WhereIF(search.MstId > 0, x => x.MstId == search.MstId)
            .Where(search)
            .OrderBy(x => x.OrderNo)
            .OrderBy(x => x.Id)
            .ToPageListAsync(pageIndex, pageSize, total);

        var datas = rows.Adapt<List<SysMessageTemplateActionOutDto>>();
        await FillNamesAsync(datas);
        return new PagedRes<SysMessageTemplateActionOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = datas
        };
    }

    /// <inheritdoc />
    public async Task<List<SysMessageTemplateActionOutDto>> AllAsync(decimal templateId)
    {
        if (templateId <= 0)
        {
            return [];
        }

        var rows = await _db.Queryable<SysMessageTemplateAction>()
            .Where(x => !x.IsDeleted && x.MstId == templateId)
            .OrderBy(x => x.OrderNo)
            .OrderBy(x => x.Id)
            .ToListAsync();
        var datas = rows.Adapt<List<SysMessageTemplateActionOutDto>>();
        await FillNamesAsync(datas);
        return datas;
    }

    private async Task FillNamesAsync(List<SysMessageTemplateActionOutDto> datas)
    {
        if (datas.Count == 0)
        {
            return;
        }

        var names = await MessageActionNames.LoadAsync(_db, datas.Select(x => x.ActionCode));
        foreach (var item in datas)
        {
            item.ActionName = names.TryGetValue(item.ActionCode, out var name) ? name : item.ActionCode;
        }
    }
}

/// <summary>消息订阅的订阅人/角色（子表）只读查询服务。</summary>
public interface IMessageSubscriptionTargetService
{
    /// <summary>分页查询（按订阅 ID 过滤）。</summary>
    Task<PagedRes<SysMessageSubscriptionTargetOutDto>> ListAsync(SysMessageSubscriptionTargetSearchDto search);

    /// <summary>某条订阅的全部订阅人/角色。</summary>
    Task<List<SysMessageSubscriptionTargetOutDto>> AllAsync(decimal subscriptionId);
}

/// <summary>消息订阅的订阅人/角色（子表）只读查询实现。</summary>
public sealed class MessageSubscriptionTargetService(ISqlSugarClient db) : IMessageSubscriptionTargetService
{
    private readonly ISqlSugarClient _db = db;

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageSubscriptionTargetOutDto>> ListAsync(SysMessageSubscriptionTargetSearchDto search)
    {
        search ??= new SysMessageSubscriptionTargetSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 15 : search.PageSize;

        RefAsync<int> total = 0;
        var rows = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted)
            .WhereIF(search.MstId > 0, x => x.MstId == search.MstId)
            .Where(search)
            .OrderBy(x => x.SubscriberType)
            .OrderBy(x => x.Id)
            .ToPageListAsync(pageIndex, pageSize, total);

        var datas = rows.Adapt<List<SysMessageSubscriptionTargetOutDto>>();
        await FillNamesAsync(datas);
        return new PagedRes<SysMessageSubscriptionTargetOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = datas
        };
    }

    /// <inheritdoc />
    public async Task<List<SysMessageSubscriptionTargetOutDto>> AllAsync(decimal subscriptionId)
    {
        if (subscriptionId <= 0)
        {
            return [];
        }

        var rows = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && x.MstId == subscriptionId)
            .OrderBy(x => x.SubscriberType)
            .OrderBy(x => x.Id)
            .ToListAsync();
        var datas = rows.Adapt<List<SysMessageSubscriptionTargetOutDto>>();
        await FillNamesAsync(datas);
        return datas;
    }

    /// <summary>回填订阅人名称/编码：用户取账号+昵称，角色取名称（租户角色没有编码列）。</summary>
    private async Task FillNamesAsync(List<SysMessageSubscriptionTargetOutDto> datas)
    {
        if (datas.Count == 0)
        {
            return;
        }

        var userIds = datas.Where(x => x.SubscriberType == (int)MessageSubscriberType.User)
            .Select(x => x.SubscriberId).Distinct().ToList();
        var roleIds = datas.Where(x => x.SubscriberType == (int)MessageSubscriberType.Role)
            .Select(x => x.SubscriberId).Distinct().ToList();

        var users = userIds.Count == 0
            ? []
            : await DbScope.ForPlatform(_db.Queryable<SysUser>())
                .Where(x => userIds.Contains(x.Id))
                .Select(x => new { x.Id, x.UserCode, x.UserName, x.NickName })
                .ToListAsync();

        var tenantRoles = roleIds.Count == 0
            ? []
            : await DbScope.ForPlatform(_db.Queryable<SysRole>())
                .Where(x => roleIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name })
                .ToListAsync();

        // 平台角色和租户角色是两张表、ID 可能撞号：租户角色先查，查不到再按平台角色兜底。
        var missingRoleIds = roleIds
            .Where(id => tenantRoles.All(x => x.Id != id))
            .Distinct()
            .ToList();
        var platRoles = missingRoleIds.Count == 0
            ? []
            : await DbScope.ForPlatform(_db.Queryable<PlatRole>())
                .Where(x => missingRoleIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name, x.Code })
                .ToListAsync();

        foreach (var item in datas)
        {
            if (item.SubscriberType == (int)MessageSubscriberType.User)
            {
                var user = users.FirstOrDefault(x => x.Id == item.SubscriberId);
                item.SubscriberCode = user?.UserCode;
                item.SubscriberName = string.IsNullOrWhiteSpace(user?.NickName) ? user?.UserName : user!.NickName;
                item.SubscriberTypeText = MessageSubscriberType.User.GetDescription();
            }
            else
            {
                var tenantRole = tenantRoles.FirstOrDefault(x => x.Id == item.SubscriberId);
                if (tenantRole is not null)
                {
                    item.SubscriberName = tenantRole.Name;
                }
                else
                {
                    var platRole = platRoles.FirstOrDefault(x => x.Id == item.SubscriberId);
                    item.SubscriberCode = platRole?.Code;
                    item.SubscriberName = platRole?.Name ?? platRole?.Code;
                }

                item.SubscriberTypeText = MessageSubscriberType.Role.GetDescription();
            }
        }
    }
}
