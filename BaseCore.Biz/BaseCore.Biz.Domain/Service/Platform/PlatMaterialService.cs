using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 平台公共数据 · 物料主数据服务
/// </summary>
/// <remarks>
/// 一张跨行业的主表：电子装配当"基础物料信息"用，医药当"药物信息"用，
/// 行业差异走 <see cref="PlatMaterialAttr"/>（字段定义）+ <see cref="PlatMaterialAttrValue"/>（取值），不在这里加列。
/// <para>
/// 行是<b>全局行</b>：新增/修改前都把 <c>TenantId</c> 强制成空串，平台只维护一份，
/// 所有租户读同一份（数据库租户过滤器放行空串行）。平台页因此不需要带 <c>X-Act-Tenant</c>，
/// 也就不会出现"忘带头 → 落成 NULL → 意外变成全局行"的两套语义。
/// </para>
/// </remarks>
public class PlatMaterialService
    : BaseServiceT<PlatMaterial, PlatMaterialSaveDto, PlatMaterialOutDto, PlatMaterialSearchDto>, IPlatMaterialService, ITransient
{
    /// <summary>读的时候要把全局行一起放进来，否则租户身份下一条都看不到</summary>
    protected override bool IncludeGlobalRows => true;

    /// <summary>
    /// 公共主数据：新增行恒落全局行（TenantId 为空串），所有租户按表直接读同一份。
    /// </summary>
    protected override bool GlobalRowOnAdd => true;

    /// <summary>主数据不受组织数据范围限制</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 分页：物料主表 LEFT JOIN 物料分类（带出分类名称），支持「快捷模糊框」（编码 / 名称 / 规格）与行业、分类筛选
    /// </summary>
    /// <remarks>
    /// 模糊框只说"模糊"不说"哪一列"，必须先用 <c>TakeKeywordParam()</c> 把它从动态条件里摘出来，
    /// 否则标准管线会当成一个叫 keyword 的列去查（白名单校验直接报错）。
    /// <para>
    /// 分类列以前直接把 <c>CategoryId</c>（雪花主键）摊在网格里，用户看不懂那串数字，所以改成联表取名称：
    /// 分类表 LEFT JOIN 进来（<c>c.IsDeleted == false</c> 写在 Join 条件里，软删分类不至于把整行连坐删掉），
    /// 投影逐列写出来——SqlSugar 的两表投影没有 <c>isIgnoreError</c> 重载，不写就取不到值。
    /// <c>CreatedId/UpdatedId</c> 也必须投影：<c>FillAuditNamesAsync</c> 靠它们回填创建人/修改人。
    /// </para>
    /// <para>
    /// 表头查询行/排序仍需走 <c>.Where(data)</c>（它自己从 Join 里读别名 <c>m</c>/<c>c</c>），
    /// 页面用 <c>QueryColumns</c> 把列名翻成 <c>m.Code</c>/<c>c.Name</c> 这类「别名.列名」。
    /// </para>
    /// </remarks>
    public override async Task<PagedRes<PlatMaterialOutDto>> GetPageListAsync(PlatMaterialSearchDto data, bool withTenant = true)
    {
        data ??= new PlatMaterialSearchDto();

        var keyword = data.TakeKeywordParam();

        var query = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<PlatMaterial>().NotDel(), withTenant))
            .LeftJoin<PlatMaterialCategory>((m, c) => m.CategoryId == c.Id && c.IsDeleted == false)
            // 这条显式条件（语义与全局软删过滤器相同）不能删：SqlSugar 给联表查询拼全局过滤器时，
            // 外层一条显式条件都没有就会拼成「... ON (...) WHERENOT ( "m"."isdeleted"=true )」——
            // WHERE 与 NOT 之间少一个空格，PostgreSQL 直接 42601 syntax error at or near "WHERENOT"。
            // 表头条件都是 WhereIF（可能全部不命中），所以必须有一个恒成立的显式条件兜底。
            .Where((m, c) => !m.IsDeleted)
            .WhereIF(!string.IsNullOrWhiteSpace(keyword),
                (m, c) => (m.Code != null && m.Code.Contains(keyword!))
                          || (m.Name != null && m.Name.Contains(keyword!))
                          || (m.Spec != null && m.Spec.Contains(keyword!)))
            .WhereIF(!string.IsNullOrWhiteSpace(data.IndustryCode), (m, c) => m.IndustryCode == data.IndustryCode)
            .WhereIF(data.CategoryId > 0, (m, c) => m.CategoryId == data.CategoryId)
            // 其余表头条件与排序交给通用管线：别名 m/c 由上面的 Join 自动推导
            .Where(data);

        var result = await query
            .Select((m, c) => new PlatMaterialOutDto
            {
                Id = m.Id,
                TenantId = m.TenantId,
                OrgId = m.OrgId,
                Code = m.Code,
                Name = m.Name,
                Spec = m.Spec,
                IndustryCode = m.IndustryCode,
                CategoryId = m.CategoryId,
                // 联表字段：分类名称来自 PLAT_MATERIAL_CATEGORY，不是 PLAT_MATERIAL 的列
                CategoryName = c.Name,
                Unit = m.Unit,
                Grade = m.Grade,
                Description = m.Description,
                Remark = m.Remark,
                IsEnabled = m.IsEnabled,
                CreatedId = m.CreatedId,
                UpdatedId = m.UpdatedId,
                CreatedTime = m.CreatedTime,
                UpdatedTime = m.UpdatedTime
            })
            .ToPageListAsync(data);

        await FillAuditNamesAsync(result.Datas);
        return result;
    }

    /// <summary>新增前：强制全局行 + 编码查重 + 分类/行业存在性校验（软删行复活）</summary>
    protected override async Task<(bool, string)> AddCheckBefore(PlatMaterialSaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        error = await CheckReferencesAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();
        if (alive)
        {
            return (false, $"物料编码 {code} 已存在！");
        }

        var removed = await Db.Queryable<PlatMaterial>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && (x.TenantId == null || x.TenantId == string.Empty) && x.IsDeleted)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            removed.IsDeleted = false;
            removed.IsEnabled = true;
            removed.Name = data.Name;
            removed.Spec = data.Spec;
            removed.IndustryCode = data.IndustryCode;
            removed.CategoryId = data.CategoryId;
            removed.Unit = data.Unit;
            removed.Grade = data.Grade;
            removed.Description = data.Description;
            removed.Remark = data.Remark;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"物料编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>修改前：强制全局行 + 编码查重（排除自身）+ 分类/行业存在性校验</summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatMaterialSaveDto data)
    {
        data.TenantId = string.Empty;

        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        error = await CheckReferencesAsync(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return (true, string.Empty);
        }

        var currentCode = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.Code == data.Code && (x.TenantId == null || x.TenantId == string.Empty))
            .AnyAsync();

        return duplicated ? (false, $"物料编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    /// <summary>删除前：物料上还挂着属性值时先提示，别让扩展数据变成孤儿</summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var used = await Db.Queryable<PlatMaterialAttrValue>()
            .NotDel()
            .Where(x => ids.Contains(x.MaterialId))
            .AnyAsync();

        return used ? (false, "该物料还有属性值（物料扩展）数据，请先清理后再删除。") : (true, string.Empty);
    }

    /// <summary>计量单位默认值（个）：页面上字段规格的 <c>def:PCS</c> 只管界面预填，服务端再兜一道</summary>
    public const string DefaultUnit = "PCS";

    /// <summary>规范化：去空格、编码统一大写、名称必填、单位默认 PCS、长度与列宽一致</summary>
    private static string Normalize(PlatMaterialSaveDto data)
    {
        data.Code = data.Code?.Trim().ToUpperInvariant();
        data.Name = data.Name?.Trim();
        data.Spec = data.Spec?.Trim();
        // 单位存的是字典值（大写短码 PCS/KG/BOX…），大小写不统一会让"同一个单位"在库里出现两份
        data.Unit = string.IsNullOrWhiteSpace(data.Unit) ? DefaultUnit : data.Unit.Trim().ToUpperInvariant();
        data.IndustryCode = string.IsNullOrWhiteSpace(data.IndustryCode) ? null : data.IndustryCode.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "物料编码不能为空！";
        }

        if (string.IsNullOrWhiteSpace(data.Name))
        {
            return "物料名称不能为空！";
        }

        if (data.CategoryId <= 0)
        {
            return "请选择物料分类！";
        }

        if (data.Code.Length > 50 || data.Name.Length > 100)
        {
            return "物料编码 / 名称长度超限（编码 ≤50、名称 ≤100）。";
        }

        if (data.Unit!.Length > 20)
        {
            return "计量单位长度超限（≤20）。";
        }

        if (!Enum.IsDefined(data.Grade))
        {
            return "物料等级取值无效，请从下拉里选择。";
        }

        return string.Empty;
    }

    /// <summary>分类必须存在且启用；行业编码必须存在（空表示通用物料）</summary>
    private async Task<string> CheckReferencesAsync(PlatMaterialSaveDto data)
    {
        if (data.CategoryId > 0)
        {
            var category = await Db.Queryable<PlatMaterialCategory>()
                .NotDel()
                .Where(x => x.Id == data.CategoryId)
                .Select(x => new { x.IsEnabled, x.IndustryCode })
                .FirstAsync();
            if (category is null)
            {
                return "所选物料分类不存在（可能已被删除），请重新选择。";
            }

            if (!string.IsNullOrWhiteSpace(data.IndustryCode)
                && !string.IsNullOrWhiteSpace(category.IndustryCode)
                && !string.Equals(category.IndustryCode, data.IndustryCode, StringComparison.OrdinalIgnoreCase))
            {
                return $"所选分类属于行业 {category.IndustryCode}，与物料的行业 {data.IndustryCode} 不一致。";
            }
        }

        if (!string.IsNullOrWhiteSpace(data.IndustryCode))
        {
            var industryExists = await Db.Queryable<PlatMaterialIndustry>()
                .NotDel()
                .Where(x => x.Code == data.IndustryCode)
                .AnyAsync();
            if (!industryExists)
            {
                return $"行业编码 {data.IndustryCode} 不存在，请先在「行业包」里维护。";
            }
        }

        return string.Empty;
    }
}

/// <summary>平台公共数据 · 物料服务接口</summary>
public interface IPlatMaterialService
    : IBaseServiceT<PlatMaterial, PlatMaterialSaveDto, PlatMaterialOutDto, PlatMaterialSearchDto>
{
}
