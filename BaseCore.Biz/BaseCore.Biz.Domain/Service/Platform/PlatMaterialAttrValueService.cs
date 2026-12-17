using System.Globalization;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 平台公共数据 · 物料属性取值（EAV）服务
/// </summary>
/// <remarks>
/// 补的是「物料属性定义」（<see cref="PlatMaterialAttr"/>）与「物料信息」（<see cref="PlatMaterial"/>）之间
/// 缺的那一环：定义说"这个行业有这些字段"，取值说"这个物料的这些字段填了什么"。
/// <para>
/// 与 <c>BaseServiceT</c> 那套通用 CRUD 不同，这里的入口是<b>按物料整体读写</b>（一个物料一次提交所有属性值）：
/// 界面上是一张表单，逐行调用通用增删改只会把"必填校验"和"类型解析"散到前端去。
/// </para>
/// <para>
/// 值按属性定义的 <c>DataType</c> 落到对应列（文本/数字/日期/布尔），只落一列、其余置空；
/// 属性改了类型时旧列的值会被清掉，不会留下两列各一半的脏数据。
/// </para>
/// </remarks>
public interface IPlatMaterialAttrValueService
{
    /// <summary>取某物料的适用属性定义与当前取值</summary>
    Task<PlatMaterialAttrValueLoadDto> LoadAsync(decimal materialId);

    /// <summary>保存某物料的属性取值（未出现在请求里的属性保持原值）</summary>
    Task<bool> SaveAsync(PlatMaterialAttrValueSaveRequest request);
}

/// <inheritdoc cref="IPlatMaterialAttrValueService" />
public class PlatMaterialAttrValueService(ISqlSugarClient Db, UserContextService UserContext)
    : IPlatMaterialAttrValueService, ITransient
{
    /// <summary>文本值列长度（<c>PLAT_MATERIAL_ATTR_VALUE.ValueText</c> 是 varchar(500)）</summary>
    private const int MaxTextLength = 500;

    /// <inheritdoc />
    public async Task<PlatMaterialAttrValueLoadDto> LoadAsync(decimal materialId)
    {
        if (materialId <= 0)
        {
            throw Oops.Err(400, "缺少物料标识。");
        }

        var material = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.Id == materialId)
            .FirstAsync()
            ?? throw Oops.Err(404, "物料不存在或已删除，请刷新列表后重试。");

        var attrs = await ApplicableAttrsAsync(material);

        var values = await Db.Queryable<PlatMaterialAttrValue>()
            .NotDel()
            .Where(x => x.MaterialId == materialId)
            .ToListAsync();
        var valueByAttr = values.GroupBy(x => x.AttrId).ToDictionary(g => g.Key, g => g.First());

        var result = new PlatMaterialAttrValueLoadDto
        {
            MaterialId = material.Id,
            MaterialCode = material.Code,
            MaterialName = material.Name
        };

        foreach (var attr in attrs)
        {
            var item = new PlatMaterialAttrValueItemDto
            {
                AttrId = attr.Id,
                Code = attr.Code,
                Name = attr.Name,
                DataType = attr.DataType,
                Unit = attr.Unit,
                IsRequired = attr.IsRequired,
                OrderNo = attr.OrderNo,
                Options = SplitOptions(attr.Options)
            };

            if (valueByAttr.TryGetValue(attr.Id, out var value))
            {
                item.ValueText = value.ValueText;
                item.ValueNumber = value.ValueNumber;
                item.ValueDate = value.ValueDate;
                item.ValueBool = value.ValueBool;
            }

            result.Items.Add(item);
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<bool> SaveAsync(PlatMaterialAttrValueSaveRequest request)
    {
        if (request is null || request.MaterialId <= 0)
        {
            throw Oops.Err(400, "缺少物料标识。");
        }

        var material = await Db.Queryable<PlatMaterial>()
            .NotDel()
            .Where(x => x.Id == request.MaterialId)
            .FirstAsync()
            ?? throw Oops.Err(404, "物料不存在或已删除，请刷新列表后重试。");

        var attrById = (await ApplicableAttrsAsync(material)).ToDictionary(x => x.Id);

        // 软删行也要取出来：某个属性值之前被清空过（软删），再次填写要复活它，
        // 否则会撞 (MaterialId, AttrId) 唯一索引。
        var existingRows = await Db.Queryable<PlatMaterialAttrValue>()
            .IgnoreAllFilters()
            .Where(x => x.MaterialId == request.MaterialId)
            .ToListAsync();
        var existingByAttr = existingRows.GroupBy(x => x.AttrId).ToDictionary(g => g.Key, g => g.First());

        var inserts = new List<PlatMaterialAttrValue>();
        var updates = new List<PlatMaterialAttrValue>();
        var errors = new List<string>();

        foreach (var item in request.Items ?? [])
        {
            // 属性定义在弹窗打开后被删 / 改了适用范围：这份提交对它已经没有意义，跳过而不是让整张表单保存失败。
            if (!attrById.TryGetValue(item.AttrId, out var attr))
            {
                continue;
            }

            existingByAttr.TryGetValue(item.AttrId, out var row);

            var error = ResolveValue(attr, item.Value, out var text, out var number, out var date, out var flag);
            if (error is not null)
            {
                errors.Add(error);
                continue;
            }

            var isEmpty = text is null && number is null && date is null && flag is null;
            if (isEmpty)
            {
                if (attr.IsRequired)
                {
                    errors.Add($"属性「{attr.Name}」为必填项，请填写。");
                    continue;
                }

                if (row is not null && !row.IsDeleted)
                {
                    // 清空 = 软删这一行（唯一索引不认 IsDeleted，硬删再插会撞索引；软删后复用同一行）
                    row.IsDeleted = true;
                    ClearValues(row);
                    row.UpdatedId = UserContext.UserId;
                    updates.Add(row);
                }

                continue;
            }

            if (row is null)
            {
                row = new PlatMaterialAttrValue
                {
                    Id = YitIdHelper.NextId(),
                    TenantId = string.Empty,
                    MaterialId = request.MaterialId,
                    AttrId = item.AttrId,
                    CreatedId = UserContext.UserId,
                    UpdatedId = 0,
                    IsDeleted = false
                };
                inserts.Add(row);
            }
            else
            {
                row.UpdatedId = UserContext.UserId;
                updates.Add(row);
            }

            row.IsDeleted = false;
            row.IsEnabled = true;
            row.ValueText = text;
            row.ValueNumber = number;
            row.ValueDate = date;
            row.ValueBool = flag;
        }

        if (errors.Count > 0)
        {
            throw Oops.Err(400, string.Join("；", errors));
        }

        if (inserts.Count == 0 && updates.Count == 0)
        {
            return true;
        }

        await Db.Ado.BeginTranAsync();
        try
        {
            if (inserts.Count > 0)
            {
                await Db.Insertable(inserts).ExecuteCommandAsync();
            }

            if (updates.Count > 0)
            {
                await Db.Updateable(updates).ExecuteCommandAsync();
            }

            await Db.Ado.CommitTranAsync();
        }
        catch
        {
            await Db.Ado.RollbackTranAsync();
            throw;
        }

        return true;
    }

    /// <summary>
    /// 取「适用于该物料」的属性定义：行业为空串表示所有行业通用，分类 0 表示该行业下所有物料。
    /// </summary>
    /// <remarks>
    /// 判定只在这里做一份，界面上再按需过滤就一定会和这里走偏（比如"分类为空 vs 0"）。
    /// 停用的属性（IsEnabled=false）不出现在表单里，历史取值也不展示——定义都停了，再让用户改值没有意义。
    /// </remarks>
    private Task<List<PlatMaterialAttr>> ApplicableAttrsAsync(PlatMaterial material)
    {
        var industryCode = material.IndustryCode;
        var categoryId = material.CategoryId;

        return Db.Queryable<PlatMaterialAttr>()
            .NotDel()
            .Where(x => x.IsEnabled)
            .Where(x => x.IndustryCode == null || x.IndustryCode == string.Empty || x.IndustryCode == industryCode)
            .Where(x => x.CategoryId == 0 || x.CategoryId == categoryId)
            .OrderBy(x => new { x.OrderNo, x.Code })
            .ToListAsync();
    }

    /// <summary>
    /// 按属性的数据类型解析提交上来的字符串；返回 null 表示解析成功，否则返回给用户看的中文原因。
    /// </summary>
    /// <remarks>
    /// 空串 / 全空白 = 清空（各 out 参数都保持 null），必填由调用方判定。
    /// 下拉候选值时大小写不敏感地匹配回定义里的写法，避免同一候选值在库里出现两种大小写。
    /// </remarks>
    private static string? ResolveValue(PlatMaterialAttr attr,
        string? raw, out string? text, out decimal? number, out DateTime? date, out bool? flag)
    {
        text = null;
        number = null;
        date = null;
        flag = null;

        var value = raw?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length > MaxTextLength)
        {
            return $"属性「{attr.Name}」的内容过长（超过 {MaxTextLength} 个字符）。";
        }

        switch ((attr.DataType ?? "text").Trim().ToLowerInvariant())
        {
            case "number":
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedNumber))
                {
                    return $"属性「{attr.Name}」必须是数字。";
                }

                number = parsedNumber;
                return null;

            case "date":
                if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                {
                    return $"属性「{attr.Name}」必须是日期（如 2026-11-19）。";
                }

                date = parsedDate;
                return null;

            case "bool":
                if (!TryParseBool(value, out var parsedFlag))
                {
                    return $"属性「{attr.Name}」只能是「是」或「否」。";
                }

                flag = parsedFlag;
                return null;

            case "select":
                var options = SplitOptions(attr.Options);
                if (options.Count == 0)
                {
                    // 定义成下拉却没维护候选值：当成文本框用，别把用户输入整条挡掉
                    text = value;
                    return null;
                }

                var matched = options.FirstOrDefault(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
                if (matched is null)
                {
                    return $"属性「{attr.Name}」的取值必须是候选项之一：{string.Join(" / ", options)}。";
                }

                text = matched;
                return null;

            default:
                text = value;
                return null;
        }
    }

    /// <summary>布尔取值的宽松解析：界面提交是 / 否，接口调用方可能传 true / false / 1 / 0</summary>
    private static bool TryParseBool(string value, out bool result)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "true":
            case "1":
            case "y":
            case "yes":
            case "是":
                result = true;
                return true;
            case "false":
            case "0":
            case "n":
            case "no":
            case "否":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    /// <summary>候选值：属性表里存的是逗号分隔串（中英文逗号都认）</summary>
    private static List<string> SplitOptions(string? options)
    {
        if (string.IsNullOrWhiteSpace(options))
        {
            return [];
        }

        return options
            .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>清空四列类型化的值</summary>
    private static void ClearValues(PlatMaterialAttrValue row)
    {
        row.ValueText = null;
        row.ValueNumber = null;
        row.ValueDate = null;
        row.ValueBool = null;
    }
}
