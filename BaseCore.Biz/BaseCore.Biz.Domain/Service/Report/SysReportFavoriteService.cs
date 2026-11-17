using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表收藏（个人维度）
/// </summary>
public interface ISysReportFavoriteService : IScoped
{
    /// <summary>
    /// 当前用户在当前租户作用域下的收藏列表（含报表编码/名称/布局）
    /// </summary>
    Task<List<SysReportFavoriteOutDto>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 切换收藏状态：未收藏则新增、已收藏则软删；返回切换后的状态与提示
    /// </summary>
    Task<(bool Favorited, string Message)> ToggleAsync(decimal reportId, CancellationToken cancellationToken = default);
}

/// <summary>
/// 报表收藏服务：按「租户 + 用户 + 报表」唯一，收藏条数不影响报表本身。
/// </summary>
public sealed class SysReportFavoriteService(ISqlSugarClient db) : ISysReportFavoriteService
{
    public async Task<List<SysReportFavoriteOutDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var userId = HttpContextHelper.UserId;
        if (userId <= 0)
        {
            return [];
        }

        var favorites = await db.Queryable<SysReportFavorite>()
            .WithTenant()
            .NotDel()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.SortNo)
            .OrderBy(x => x.CreatedTime, OrderByType.Desc)
            .ToListAsync(cancellationToken);

        if (favorites.Count == 0)
        {
            return [];
        }

        var reportIds = favorites.Select(x => x.ReportId).Distinct().ToList();
        var reports = await db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => reportIds.Contains(x.Id))
            .Select(x => new SysReportFavoriteOutDto
            {
                ReportId = x.Id,
                ReportCode = x.Code,
                ReportName = x.Name,
                Category = x.Category,
                LayoutMode = x.LayoutMode
            })
            .ToListAsync(cancellationToken);

        var map = reports.ToDictionary(x => x.ReportId);
        var list = new List<SysReportFavoriteOutDto>(favorites.Count);
        foreach (var favorite in favorites)
        {
            // 报表被删后收藏行仍在：直接跳过，不返回悬空项
            if (!map.TryGetValue(favorite.ReportId, out var report))
            {
                continue;
            }

            report.Id = favorite.Id;
            report.TenantId = favorite.TenantId;
            report.UserId = favorite.UserId;
            report.ReportId = favorite.ReportId;
            report.SortNo = favorite.SortNo;
            report.CreatedTime = favorite.CreatedTime;
            list.Add(report);
        }

        return list;
    }

    public async Task<(bool Favorited, string Message)> ToggleAsync(decimal reportId,
        CancellationToken cancellationToken = default)
    {
        var userId = HttpContextHelper.UserId;
        if (userId <= 0 || reportId <= 0)
        {
            return (false, "缺少用户或报表信息，无法收藏。");
        }

        var existing = await db.Queryable<SysReportFavorite>()
            .WithTenant()
            .Where(x => x.ReportId == reportId && x.UserId == userId)
            .FirstAsync(cancellationToken);

        if (existing is not null && !existing.IsDeleted)
        {
            await db.Updateable<SysReportFavorite>()
                .SetColumns(x => new SysReportFavorite
                {
                    IsDeleted = true,
                    UpdatedId = userId,
                    UpdatedTime = DateTime.Now
                })
                .Where(x => x.Id == existing.Id)
                .ExecuteCommandAsync(cancellationToken);
            return (false, "已取消收藏。");
        }

        var report = await db.Queryable<SysReport>()
            .WithTenant()
            .NotDel()
            .Where(x => x.Id == reportId)
            .FirstAsync(cancellationToken);
        if (report is null)
        {
            return (false, "报表不存在，或者不属于当前租户。");
        }

        var now = DateTime.Now;
        if (existing is not null)
        {
            // 曾经取消过收藏：原地复活，避免唯一索引上堆积被删行
            await db.Updateable<SysReportFavorite>()
                .SetColumns(x => new SysReportFavorite
                {
                    IsDeleted = false,
                    IsEnabled = true,
                    UpdatedId = userId,
                    UpdatedTime = now
                })
                .Where(x => x.Id == existing.Id)
                .ExecuteCommandAsync(cancellationToken);
            return (true, "已收藏。");
        }

        var tenantId = HttpContextHelper.DataTenantId;
        await db.Insertable(new SysReportFavorite
        {
            Id = YitIdHelper.NextId(),
            TenantId = tenantId,
            ReportId = reportId,
            UserId = userId,
            SortNo = 0,
            IsDeleted = false,
            IsEnabled = true,
            CreatedId = userId,
            CreatedTime = now,
            UpdatedId = userId,
            UpdatedTime = now
        }).ExecuteCommandAsync(cancellationToken);

        return (true, "已收藏。");
    }
}
