using BaseCore;
using SqlSugar;
using System.Text.Json;

/// <summary>
/// BaseSearch 转 ConditionalModel 扩展类
/// </summary>
public static class BaseSearchExtensions
{
    /// <summary>
    /// 将 BaseSearch 转换为 List IConditionalModel
    /// </summary>
    /// <param name="search"></param>
    /// <returns></returns>
    public static List<IConditionalModel> ToConditionalModels(this BaseSearch search)
    {
        var conditionalList = new List<IConditionalModel>();

        if (search?.QueryParams?.FiledParams == null || !search.QueryParams.FiledParams.Any())
            return conditionalList;

        foreach (var field in search.QueryParams.FiledParams)
        {
            if (string.IsNullOrEmpty(field.FiledName))
                continue;

            // 跳过空值的条件（除非是特殊查询类型）
            if (!IsAllowEmptyValue(field.ConditionalType))
                continue;

            var conditional = CreateConditionalModel(field);
            if (conditional != null)
            {
                conditionalList.Add(conditional);
            }
        }

        return conditionalList;
    }

    /// <summary>
    /// 创建单个 ConditionalModel
    /// </summary>
    private static ConditionalModel CreateConditionalModel(FiledParam field)
    {
        // var conditionalType = ConditionTypeMapper.Map(field.FiledType);
        var conditionalType = field.ConditionalType ;
        var fieldValue = field.FiledValue;

        // 特殊处理模糊查询
        switch (conditionalType)
        {
            case ConditionalType.Like:
                fieldValue = $"%{field.FiledValue}%";
                break;
            case ConditionalType.LikeLeft:
                fieldValue = $"%{field.FiledValue}";
                break;
            case ConditionalType.LikeRight:
                fieldValue = $"{field.FiledValue}%";
                break;
            case ConditionalType.In:
            case ConditionalType.NotIn:
            case ConditionalType.InLike:
                // In 查询的值格式：1,2,3 或 'a','b','c'
                fieldValue = field.FiledValue;
                break;
            case ConditionalType.Range:
            case ConditionalType.RangeDate:
                // 范围查询的值格式：开始值|结束值
                // 例如："10|100" 或 "2024-01-01|2024-12-31"
                fieldValue = field.FiledValue;
                break;
        }
        var fileNameFull = string.IsNullOrEmpty(field.TableAs) ? field.FiledName : $"{field.TableAs}.{field.FiledName}";
        return new ConditionalModel
        {
            FieldName = fileNameFull,
            FieldValue = fieldValue,
            ConditionalType = conditionalType
        };
    }

    /// <summary>
    /// 判断条件类型是否允许空值
    /// </summary>
    private static bool IsAllowEmptyValue(ConditionalType type)
    {
        return type == ConditionalType.IsNullOrEmpty ||
               type == ConditionalType.IsNot ||
               type == ConditionalType.EqualNull;
    }

    /// <summary>
    /// 转换为排序模型
    /// </summary>
    public static List<OrderByModel> ToOrderByModels(this BaseSearch search)
    {
        var orderByList = new List<OrderByModel>();

        if (search?.QueryParams?.FiledParams == null)
            return orderByList;

        var sortFields = search.QueryParams.FiledParams
            .Where(f => !string.IsNullOrEmpty(f.FiledName))
            .ToList();

        foreach (var field in sortFields)
        {
            orderByList.Add(new OrderByModel
            {
                FieldName = field.FiledName,
                OrderByType = field.IsDesc ? OrderByType.Desc : OrderByType.Asc
            });
        }

        return orderByList;
    }


/// <summary>
/// 前端传递的条件类型（映射到 SqlSugar.ConditionalType）
/// </summary>
public static class ConditionTypeMapper
    {
        public static ConditionalType Map(string filedType)
        {
            return filedType?.ToLower() switch
            {
                "equal" or "eq" => ConditionalType.Equal,
                "like" or "contains" => ConditionalType.Like,
                "likeleft" => ConditionalType.LikeLeft,
                "likeright" => ConditionalType.LikeRight,
                "greater" or "gt" => ConditionalType.GreaterThan,
                "greaterorequal" or "ge" => ConditionalType.GreaterThanOrEqual,
                "less" or "lt" => ConditionalType.LessThan,
                "lessorequal" or "le" => ConditionalType.LessThanOrEqual,
                "in" => ConditionalType.In,
                "notin" => ConditionalType.NotIn,
                "notequal" or "ne" => ConditionalType.NoEqual,
                "isnullorempty" => ConditionalType.IsNullOrEmpty,
                "isnot" => ConditionalType.IsNot,
                "nolike" => ConditionalType.NoLike,
                "equalnull" => ConditionalType.EqualNull,
                "inlike" => ConditionalType.InLike,
                "range" => ConditionalType.Range,
                "rangeDate" => ConditionalType.RangeDate,
                _ => ConditionalType.Equal // 默认为等于
            };
        }
    }
}