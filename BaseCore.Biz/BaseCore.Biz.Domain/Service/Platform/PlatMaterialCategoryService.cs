using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 平台公共数据 · 物料分类服务（树）
/// </summary>
/// <remarks>
/// 父分类用 <see cref="BaseMst.MstId"/>；分类行同样是全局行（<c>TenantId</c> 空串）。
/// 删除时要求"没有子分类、没有被物料引用"，避免树上出现断枝。
/// </remarks>
public class PlatMaterialCategoryService
    : BaseServiceT<PlatMaterialCategory, PlatMaterialCategorySaveDto, PlatMaterialCategoryOutDto, PlatMaterialCategorySearchDto>, IPlatMaterialCategoryService, ITransient
{
    /// <summary>读的时候要把全局行一起放进来</summary>
    protected override bool IncludeGlobalRows => true;

    /// <summary>
    /// 公共主数据：新增行恒落全局行（TenantId 为空串），所有租户按表直接读同一份。
    /// </summary>
    protected override bool GlobalRowOnAdd => true;

    /// <summary>主数据不受组织数据范围限制</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 分页列表：父分类带名称，不把雪花主键摊给用户看（项目规则：列表里的外键列显示名称）
    /// </summary>
    /// <remarks>
    /// 这里刻意**不用** SQL 自连接：分类表的父子都在同一张表，自连接要起两个别名、
    /// 还要照顾软删过滤器与表头查询/排序的别名映射，代价比收益大。一页只有 20 行的父 ID，
    /// 取出来批量查一次名字再回填就够了（<c>MstId</c> 只有 0 和少量父分类）。
    /// </remarks>
    public override async Task<PagedRes<PlatMaterialCategoryOutDto>> GetPageListAsync(PlatMaterialCategorySearchDto data, bool withTenant = true)
    {
        var result = await base.GetPageListAsync(data, withTenant);
        await FillParentNamesAsync(result.Datas);
        return result;
    }

    /// <summary>按 MstId 批量回填父分类名称（一次查询，不做 N+1）</summary>
    private async Task FillParentNamesAsync(List<PlatMaterialCategoryOutDto>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        var parentIds = rows.Where(x => x.MstId > 0).Select(x => x.MstId).Distinct().ToList();
        if (parentIds.Count == 0)
        {
            return;
        }

        var parents = await DbNow.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => parentIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToListAsync();
        if (parents.Count == 0)
        {
            return;
        }

        var names = parents.ToDictionary(x => x.Id, x => x.Name);
        foreach (var row in rows)
        {
            if (row.MstId > 0 && names.TryGetValue(row.MstId, out var parentName))
            {
                row.ParentName = parentName;
            }
        }
    }

    /// <summary>新增前：强制全局行 + 编码查重 + 父分类校验（软删行复活）</summary>
    protected override async Task<(bool, string)> AddCheckBefore(PlatMaterialCategorySaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        error = await CheckParentAsync(data, 0);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();
        if (alive)
        {
            return (false, $"分类编码 {code} 已存在！");
        }

        var removed = await Db.Queryable<PlatMaterialCategory>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty) && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            removed.IsDeleted = false;
            removed.IsEnabled = true;
            removed.Name = data.Name;
            removed.MstId = data.MstId;
            removed.IndustryCode = data.IndustryCode;
            removed.Description = data.Description;
            removed.OrderNo = data.OrderNo;
            removed.Remark = data.Remark;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"分类编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>修改前：强制全局行 + 编码查重 + 父分类校验（不能挂到自己或自己的下级上）</summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatMaterialCategorySaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        error = await CheckParentAsync(data, data.Id);
        if (error.Length > 0)
        {
            return (false, error);
        }

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return (true, string.Empty);
        }

        var currentCode = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => x.Code == data.Code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();

        return duplicated ? (false, $"分类编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    /// <summary>删除前：有子分类或被物料引用时不允许删</summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var hasChild = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => ids.Contains(x.MstId))
            .AnyAsync();
        if (hasChild)
        {
            return (false, "该分类下还有子分类，请先删除子分类。");
        }

        var used = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => ids.Contains(x.CategoryId))
            .AnyAsync();

        return used ? (false, "该分类下还有物料，请先把物料改到别的分类。") : (true, string.Empty);
    }

    /// <summary>规范化：去空格、编码统一大写、名称必填、父 ID 不能为负</summary>
    private static string Normalize(PlatMaterialCategorySaveDto data)
    {
        data.Code = data.Code?.Trim().ToUpperInvariant();
        data.Name = data.Name?.Trim();
        data.IndustryCode = string.IsNullOrWhiteSpace(data.IndustryCode) ? null : data.IndustryCode.Trim().ToUpperInvariant();
        data.Remark = string.IsNullOrWhiteSpace(data.Remark) ? null : data.Remark.Trim();

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "分类编码不能为空！";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "分类名称不能为空！";
        }

        if (data.Code.Length > 50 || data.Name.Length > 50)
        {
            return "分类编码 / 名称长度超限（各 ≤50）。";
        }

        if (data.Remark is { Length: > 200 })
        {
            return "备注长度超限（≤200）。";
        }

        if (data.MstId < 0)
        {
            return "父分类不合法。";
        }

        return string.Empty;
    }

    /// <summary>
    /// 父分类校验：存在、不能是自己、不能是自己的后代；并顺带校验行业一致
    /// </summary>
    /// <param name="data">待保存的分类</param>
    /// <param name="selfId">自己的主键（新增传 0）</param>
    private async Task<string> CheckParentAsync(PlatMaterialCategorySaveDto data, decimal selfId)
    {
        if (data.MstId <= 0)
        {
            return string.Empty;
        }

        if (selfId > 0 && data.MstId == selfId)
        {
            return "父分类不能是自己。";
        }

        var parent = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => x.Id == data.MstId)
            .Select(x => new { x.IndustryCode })
            .FirstAsync();
        if (parent is null)
        {
            return "父分类不存在（可能已被删除），请重新选择。";
        }

        if (!string.IsNullOrWhiteSpace(parent.IndustryCode)
            && !string.IsNullOrWhiteSpace(data.IndustryCode)
            && !string.Equals(parent.IndustryCode, data.IndustryCode, StringComparison.OrdinalIgnoreCase))
        {
            return $"父分类属于行业 {parent.IndustryCode}，与当前分类的行业 {data.IndustryCode} 不一致。";
        }

        // 不能挂到自己的后代上（否则树出现环）：往下逐层找一遍
        if (selfId > 0)
        {
            var all = await DbNow.Queryable<PlatMaterialCategory>()
                .NotDel()
                .Select(x => new { x.Id, x.MstId })
                .ToListAsync();
            var cursor = data.MstId;
            var guard = 0;
            while (cursor > 0 && guard++ < 100)
            {
                if (cursor == selfId)
                {
                    return "父分类不能是自己的下级（会形成环）。";
                }

                cursor = all.FirstOrDefault(x => x.Id == cursor)?.MstId ?? 0;
            }
        }

        return string.Empty;
    }
}

/// <summary>平台公共数据 · 物料分类服务接口</summary>
public interface IPlatMaterialCategoryService
    : IBaseServiceT<PlatMaterialCategory, PlatMaterialCategorySaveDto, PlatMaterialCategoryOutDto, PlatMaterialCategorySearchDto>
{
}
