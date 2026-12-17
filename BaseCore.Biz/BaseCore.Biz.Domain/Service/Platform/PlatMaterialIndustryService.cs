using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 平台公共数据 · 行业包服务
/// </summary>
/// <remarks>
/// 行业包是「公共数据」模块的第一层，电子装配与医药各占一行；行本身是<b>全局行</b>
/// （<c>TenantId</c> 写空串），平台只维护一份，所有租户按表读取。
/// </remarks>
public class PlatMaterialIndustryService
    : BaseServiceT<PlatMaterialIndustry, PlatMaterialIndustrySaveDto, PlatMaterialIndustryOutDto, PlatMaterialIndustrySearchDto>, IPlatMaterialIndustryService, ITransient
{
    /// <summary>读的时候要把全局行（TenantId 为空）一起放进来，否则租户身份下一条都看不到</summary>
    protected override bool IncludeGlobalRows => true;

    /// <summary>
    /// 公共主数据：新增行恒落全局行（TenantId 为空串），所有租户按表直接读同一份。
    /// </summary>
    protected override bool GlobalRowOnAdd => true;

    /// <summary>主数据不受组织数据范围限制，否则组织范围的管理员会看不全</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>新增前：强制全局行 + 编码查重（软删行复活，避免撞唯一索引）</summary>
    protected override async Task<(bool, string)> AddCheckBefore(PlatMaterialIndustrySaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<PlatMaterialIndustry>()
            .NotDel()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();
        if (alive)
        {
            return (false, $"行业编码 {code} 已存在！");
        }

        // 软删行仍然占着 (TenantId, Code) 唯一索引：原地复活，避免用户被迫换编码
        var removed = await Db.Queryable<PlatMaterialIndustry>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty) && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            removed.IsDeleted = false;
            removed.IsEnabled = true;
            removed.Name = data.Name;
            removed.Description = data.Description;
            removed.OrderNo = data.OrderNo;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"行业编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>修改前：强制全局行 + 编码查重（排除自身）</summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatMaterialIndustrySaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var current = await Db.Queryable<PlatMaterialIndustry>()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (!string.Equals(current, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            var duplicated = await Db.Queryable<PlatMaterialIndustry>()
                .NotDel()
                .Where(x => x.Code == data.Code && (x.TenantId == null || x.TenantId == string.Empty))
                .AnyAsync();
            if (duplicated)
            {
                return (false, $"行业编码 {data.Code} 已存在！");
            }
        }

        return (true, string.Empty);
    }

    /// <summary>删除前：行业下还有分类 / 物料 / 属性时不允许删</summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var codes = await Db.Queryable<PlatMaterialIndustry>()
            .IgnoreAllFilters()
            .Where(x => ids.Contains(x.Id))
            .Select(x => x.Code)
            .ToListAsync();
        if (codes.Count == 0)
        {
            return (true, string.Empty);
        }

        var usedCategory = await Db.Queryable<PlatMaterialCategory>()
            .NotDel()
            .Where(x => x.IndustryCode != null && codes.Contains(x.IndustryCode))
            .AnyAsync();
        var usedMaterial = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.IndustryCode != null && codes.Contains(x.IndustryCode))
            .AnyAsync();
        var usedAttr = await Db.Queryable<PlatMaterialAttr>()
            .NotDel()
            .Where(x => x.IndustryCode != null && codes.Contains(x.IndustryCode))
            .AnyAsync();

        return usedCategory || usedMaterial || usedAttr
            ? (false, "该行业下还有分类 / 物料 / 属性定义，请先清理或换到别的行业后再删除。")
            : (true, string.Empty);
    }

    /// <summary>规范化：去空格、编码统一大写、名称必填</summary>
    private static string Normalize(PlatMaterialIndustrySaveDto data)
    {
        data.Code = data.Code?.Trim().ToUpperInvariant();
        data.Name = data.Name?.Trim();

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "行业编码不能为空！";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "行业名称不能为空！";
        }

        if (data.Code.Length > 50 || data.Name.Length > 50)
        {
            return "行业编码 / 名称长度超限（编码 ≤50、名称 ≤50）。";
        }

        return string.Empty;
    }
}

/// <summary>平台公共数据 · 行业包服务接口</summary>
public interface IPlatMaterialIndustryService
    : IBaseServiceT<PlatMaterialIndustry, PlatMaterialIndustrySaveDto, PlatMaterialIndustryOutDto, PlatMaterialIndustrySearchDto>
{
}
