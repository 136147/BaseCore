using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 平台公共数据 · 物料属性定义服务（即「物料扩展」字段模板）
/// </summary>
/// <remarks>
/// 加一个行业只要在这里加若干属性行，不用改表结构：
/// 中药材的性味归经、电子元件的封装容差都是这张表里的数据。
/// 行同样是全局行（<c>TenantId</c> 空串）。
/// </remarks>
public class PlatMaterialAttrService
    : BaseServiceT<PlatMaterialAttr, PlatMaterialAttrSaveDto, PlatMaterialAttrOutDto, PlatMaterialAttrSearchDto>, IPlatMaterialAttrService, ITransient
{
    /// <summary>支持的数据类型（与界面的下拉一致）</summary>
    private static readonly string[] DataTypes = { "text", "number", "date", "bool", "select" };

    /// <summary>读的时候要把全局行一起放进来</summary>
    protected override bool IncludeGlobalRows => true;

    /// <summary>
    /// 公共主数据：新增行恒落全局行（TenantId 为空串），所有租户按表直接读同一份。
    /// </summary>
    protected override bool GlobalRowOnAdd => true;

    /// <summary>主数据不受组织数据范围限制</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 列表查询：把「限定分类」的分类名称补齐
    /// </summary>
    /// <remarks>
    /// <para>
    /// 属性上的「限定分类」原来在网格里显示分类主键（雪花号），用户没法判断是哪个分类。
    /// 这里不复用物料页那种 LEFT JOIN：属性行几乎全是 <c>CategoryId = 0</c>（= 该行业全部物料），
    /// LEFT JOIN 根本匹配不到分类行，而全局软删过滤器挂的是 <c>FilterJoinPosition.Where</c>，
    /// 未匹配时 <c>NOT ("c"."isdeleted" = true)</c> 求值为 NULL，WHERE 因而把整行判掉——
    /// 左连接退化成内连接，17 条属性一条都查不出来（试过用 DbScope 摘掉软删过滤器，
    /// 在这条「套了 ApplyTenantScope/ApplyDataScope 的查询链」上并未生效，别再走那条路）。
    /// </para>
    /// <para>
    /// 所以按「物料分类」页（<c>PlatMaterialCategoryService.FillParentNamesAsync</c>）同一套做法：
    /// 先用基类的单表查询分页，再一次性把分类名查出来在内存里回填。
    /// 代价是「限定分类」列只能显示、不能排序/筛选（页面把它写成 <c>custom</c> 列），换来查询稳定。
    /// </para>
    /// <para>
    /// 分类名查询带 <c>IgnoreAllFilters()</c>：分类被软删后，历史属性行仍显示原来指向的分类名，
    /// 而不是退化成「全部分类」这种会误导的文案。
    /// </para>
    /// </remarks>
    public override async Task<PagedRes<PlatMaterialAttrOutDto>> GetPageListAsync(PlatMaterialAttrSearchDto data, bool withTenant = true)
    {
        data ??= new PlatMaterialAttrSearchDto();

        var result = await base.GetPageListAsync(data, withTenant);
        await FillCategoryNamesAsync(result.Datas);
        return result;
    }

    /// <summary>给列表行补「限定分类」名称：0 = 全部分类，其余按分类主键查名称</summary>
    private async Task FillCategoryNamesAsync(List<PlatMaterialAttrOutDto>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        var names = (await Db.Queryable<PlatMaterialCategory>()
                .IgnoreAllFilters()
                .Select(x => new { x.Id, x.Name })
                .ToListAsync())
            .ToDictionary(x => x.Id, x => x.Name);

        foreach (var row in rows)
        {
            row.CategoryName = row.CategoryId > 0
                ? names.TryGetValue(row.CategoryId, out var name) ? name : "已删除的分类"
                : "全部分类";
        }
    }

    /// <summary>新增前：强制全局行 + 编码查重 + 类型/选项校验（软删行复活）</summary>
    protected override async Task<(bool, string)> AddCheckBefore(PlatMaterialAttrSaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<PlatMaterialAttr>()
            .NotDel()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();
        if (alive)
        {
            return (false, $"属性编码 {code} 已存在！");
        }

        var removed = await Db.Queryable<PlatMaterialAttr>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty) && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            removed.IsDeleted = false;
            removed.IsEnabled = true;
            removed.Name = data.Name;
            removed.IndustryCode = data.IndustryCode;
            removed.CategoryId = data.CategoryId;
            removed.DataType = data.DataType;
            removed.Options = data.Options;
            removed.Unit = data.Unit;
            removed.IsRequired = data.IsRequired;
            removed.OrderNo = data.OrderNo;
            removed.Description = data.Description;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"属性编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>修改前：强制全局行 + 编码查重（排除自身）+ 类型/选项校验</summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatMaterialAttrSaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return (true, string.Empty);
        }

        var currentCode = await Db.Queryable<PlatMaterialAttr>()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<PlatMaterialAttr>()
            .NotDel()
            .Where(x => x.Code == data.Code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();

        return duplicated ? (false, $"属性编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    /// <summary>删除前：属性上已有取值时先提示</summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var used = await Db.Queryable<PlatMaterialAttrValue>()
            .NotDel()
            .Where(x => ids.Contains(x.AttrId))
            .AnyAsync();

        return used ? (false, "该属性已有物料取值，请先清理取值后再删除。") : (true, string.Empty);
    }

    /// <summary>规范化：去空格、编码小写（属性编码是入库键，界面上按小写下发）、类型必须合法</summary>
    private static string Normalize(PlatMaterialAttrSaveDto data)
    {
        data.Code = data.Code?.Trim().ToLowerInvariant();
        data.Name = data.Name?.Trim();
        data.IndustryCode = string.IsNullOrWhiteSpace(data.IndustryCode) ? null : data.IndustryCode.Trim().ToUpperInvariant();
        data.DataType = string.IsNullOrWhiteSpace(data.DataType) ? "text" : data.DataType!.Trim().ToLowerInvariant();
        data.Options = data.Options?.Trim();
        data.Unit = data.Unit?.Trim();

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "属性编码不能为空！";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "属性名称不能为空！";
        }

        if (data.Code.Length > 50 || data.Name.Length > 50)
        {
            return "属性编码 / 名称长度超限（各 ≤50）。";
        }

        if (!DataTypes.Contains(data.DataType, StringComparer.OrdinalIgnoreCase))
        {
            return $"数据类型只能是 {string.Join(" / ", DataTypes)} 之一。";
        }

        if (data.DataType == "select" && string.IsNullOrWhiteSpace(data.Options))
        {
            return "数据类型为下拉（select）时必须填写候选值，逗号分隔。";
        }

        return string.Empty;
    }
}

/// <summary>平台公共数据 · 物料属性定义服务接口</summary>
public interface IPlatMaterialAttrService
    : IBaseServiceT<PlatMaterialAttr, PlatMaterialAttrSaveDto, PlatMaterialAttrOutDto, PlatMaterialAttrSearchDto>
{
}
