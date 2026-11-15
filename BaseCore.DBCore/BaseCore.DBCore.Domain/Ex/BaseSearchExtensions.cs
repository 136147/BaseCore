using BaseCore;
using SqlSugar;
using System.Reflection;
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
        => ToConditionalModels(search, null);

    /// <summary>
    /// 取出网格「快捷模糊框」发来的那条条件（<see cref="FiledParam.IsKeyword"/>）并从动态条件里摘掉。
    /// </summary>
    /// <remarks>
    /// 模糊框只说「模糊」不说「哪一列」，交给标准管线只会变成一个不存在的列名（<c>keyword</c>），
    /// 而 <c>Where(search)</c> 会先做字段白名单校验，未知列直接抛错。所以每个自己拼多列 OR 的列表服务
    /// 都要先调这个方法把那条条件摘出来，再让其余条件走标准管线。
    /// </remarks>
    /// <param name="search">查询条件</param>
    /// <returns>模糊词（没有模糊条件时为 <c>null</c>）</returns>
    public static string? TakeKeywordParam(this BaseSearch? search)
    {
        var filedParams = search?.QueryParams?.FiledParams;
        if (filedParams is null || filedParams.Count == 0)
        {
            return null;
        }

        string? keyword = null;
        foreach (var item in filedParams.Where(x => x.IsKeyword).ToList())
        {
            keyword ??= item.FiledValue;
            filedParams.Remove(item);
        }

        return string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();
    }

    /// <summary>
    /// 将 BaseSearch 转换为 List IConditionalModel，并按实体列类型转换条件值
    /// </summary>
    /// <param name="search">查询条件</param>
    /// <param name="entityType">
    /// 查询实体的类型：给了类型才会把请求体里的字符串值按列的真实类型绑定成参数。
    /// 没有这一步时数字列会拿字符串参数比较，PostgreSQL 直接报
    /// “42883: operator does not exist: numeric = text”，前端只能看到“暂无数据”。
    /// </param>
    /// <returns></returns>
    public static List<IConditionalModel> ToConditionalModels(this BaseSearch search, Type? entityType)
    {
        var conditionalList = new List<IConditionalModel>();

        if (search?.QueryParams?.FiledParams == null || !search.QueryParams.FiledParams.Any())
            return conditionalList;

        var columnTypes = BuildColumnTypeMap(entityType);

        foreach (var field in search.QueryParams.FiledParams)
        {
            if (string.IsNullOrEmpty(field.FiledName))
                continue;

            // 无值类型（IsNullOrEmpty/IsNot/EqualNull）允许空值；其余类型值必须非空，否则跳过
            var allowEmptyValue = IsAllowEmptyValue(field.ConditionalType);
            if (!allowEmptyValue && string.IsNullOrWhiteSpace(field.FiledValue))
                continue;

            // 范围条件必须是“开始|结束”（也接受 SqlSugar 原生的“开始,结束”）两段值，
            // 否则生成的条件会让 SQL 报错
            if (IsRangeType(field.ConditionalType)
                && (field.FiledValue?.Contains('|') != true && field.FiledValue?.Contains(',') != true))
                continue;

            var conditional = CreateConditionalModel(field, columnTypes);
            if (conditional != null)
            {
                conditionalList.Add(conditional);
            }
        }

        return conditionalList;
    }

    /// <summary>
    /// 建“字段名 → 列类型”映射（忽略大小写），用于把请求体里的字符串值转成列的类型
    /// </summary>
    private static Dictionary<string, Type>? BuildColumnTypeMap(Type? entityType)
    {
        if (entityType == null)
        {
            return null;
        }

        // 调用方传进来的可能是查询对象（ISugarQueryable<PlatMenu> / ISugarQueryable<T1,T2,T3>）而不是实体本身，
        // 这里统一取泛型实参。**多表查询要把每个实参的属性都收进来**：只取第一个的话，
        // 联表列（t.Name / o.Name）查不到类型，条件值退化成字符串，
        // PostgreSQL 报 “42883: operator does not exist: numeric = text”，前端只能看到“暂无数据”。
        var entityTypes = entityType.IsGenericType
            ? entityType.GetGenericArguments()
            : new[] { entityType };

        var map = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in entityTypes)
        {
            if (type is null || !type.IsClass || type.IsGenericType)
            {
                continue;
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // 先到先得：主表在第一个泛型实参上，重名列（如各表都有 Name）以主表类型为准
                if (property.CanWrite && property.GetIndexParameters().Length == 0 && !map.ContainsKey(property.Name))
                {
                    map[property.Name] = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                }
            }
        }

        return map.Count == 0 ? null : map;
    }

    /// <summary>
    /// 创建单个 ConditionalModel
    /// </summary>
    private static ConditionalModel? CreateConditionalModel(FiledParam field, Dictionary<string, Type>? columnTypes)
    {
        // var conditionalType = ConditionTypeMapper.Map(field.FiledType);
        var conditionalType = field.ConditionalType;
        var fieldValue = field.FiledValue;

        // 模糊查询只能用于文本列：对数字/日期列拼 LIKE，PostgreSQL 会直接报
        // “operator does not exist: numeric ~~ text”。这种条件没有意义，直接丢掉，
        // 让查询退回“不过滤”而不是把界面打成 500。
        if (IsLikeType(conditionalType) && !IsTextColumn(columnTypes, field.FiledName))
        {
            return null;
        }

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
                // 范围查询的值格式：开始值|结束值（也兼容 SqlSugar 原生的“开始,结束”）
                // 例如："10|100" 或 "2024-01-01|2024-12-31"
                // 注意：SqlSugar 的 Range/RangeDate 实现是按逗号切的，这里必须换成逗号，
                // 否则会抛“值不是有效格式，正确是 1,2 这种中间逗号隔开”。
                fieldValue = field.FiledValue?.Replace('|', ',');
                break;
        }

        var fileNameFull = string.IsNullOrEmpty(field.TableAs) ? field.FiledName : $"{field.TableAs}.{field.FiledName}";
        return new ConditionalModel
        {
            FieldName = fileNameFull,
            FieldValue = fieldValue,
            // 关键：FieldValue 只能传字符串，真正决定参数类型的是 CSharpTypeName。
            // SqlSugar 在拼条件时走 SqlBuilderProvider.GetFieldValue → UtilMethods.ConvertDataByTypeName(CSharpTypeName, FieldValue)，
            // 把字符串转成对应 CLR 类型再绑定参数。不给类型时数字列会拿 text 参数比较，
            // PostgreSQL 直接报 “42883: operator does not exist: numeric = text”。
            CSharpTypeName = ResolveCSharpTypeName(conditionalType, columnTypes, field.FiledName),
            ConditionalType = conditionalType
        };
    }

    /// <summary>
    /// 是否模糊查询条件
    /// </summary>
    private static bool IsLikeType(ConditionalType conditionalType)
    {
        return conditionalType == ConditionalType.Like ||
               conditionalType == ConditionalType.LikeLeft ||
               conditionalType == ConditionalType.LikeRight ||
               conditionalType == ConditionalType.NoLike ||
               conditionalType == ConditionalType.InLike;
    }

    /// <summary>
    /// 是否文本列（拿不到列类型时按文本处理，保持旧行为）
    /// </summary>
    private static bool IsTextColumn(Dictionary<string, Type>? columnTypes, string fieldName)
    {
        if (columnTypes == null || !columnTypes.TryGetValue(fieldName, out var targetType))
        {
            return true;
        }

        return targetType == typeof(string) || targetType == typeof(object) || targetType == typeof(char);
    }

    /// <summary>
    /// 需要按列类型转换参数值的条件类型（模糊/集合/范围有自己的语义，不参与转换）
    /// </summary>
    private static bool NeedsColumnType(ConditionalType conditionalType)
    {
        switch (conditionalType)
        {
            case ConditionalType.Like:
            case ConditionalType.LikeLeft:
            case ConditionalType.LikeRight:
            case ConditionalType.NoLike:
            case ConditionalType.In:
            case ConditionalType.NotIn:
            case ConditionalType.InLike:
            case ConditionalType.Range:
            case ConditionalType.RangeDate:
            case ConditionalType.IsNullOrEmpty:
            case ConditionalType.IsNot:
            case ConditionalType.EqualNull:
                return false;
            default:
                return true;
        }
    }

    /// <summary>
    /// 取列对应的 CSharpTypeName（SqlSugar 只认这些名字做参数类型转换），字符串列返回 null
    /// </summary>
    private static string? ResolveCSharpTypeName(ConditionalType conditionalType, Dictionary<string, Type>? columnTypes, string fieldName)
    {
        if (columnTypes == null || !NeedsColumnType(conditionalType) || !columnTypes.TryGetValue(fieldName, out var targetType))
        {
            return null;
        }

        if (targetType == typeof(string) || targetType == typeof(object))
        {
            return null;
        }

        // 枚举在库里是整数
        if (targetType.IsEnum)
        {
            return nameof(Int32);
        }

        return targetType.Name;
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
    /// 判断是否为范围条件（值格式必须是 "开始|结束"）
    /// </summary>
    private static bool IsRangeType(ConditionalType type)
    {
        return type == ConditionalType.Range || type == ConditionalType.RangeDate;
    }

    /// <summary>
    /// 转换为排序模型
    /// </summary>
    /// <remarks>
    /// 只把“纯排序参数”当作 ORDER BY：请求里同时带着查询条件和排序，两者共用同一份 FiledParams 数组，
    /// 条件是带值的（filedValue 非空）或没值型条件（IsNullOrEmpty/IsNot/EqualNull）。
    /// 排序参数则是“字段名 + 方向 + 空值”，这里用“值为空且不是没值型条件”来识别，
    /// 这样过滤掉 like/等值/范围条件，避免用户搜一次就把列表按搜索列重排。
    /// 没有值、也不是没值型条件的项仍可能来自老前端（只传字段名当排序），为兼容一起算作排序。
    /// </remarks>
    public static List<OrderByModel> ToOrderByModels(this BaseSearch search)
    {
        var orderByList = new List<OrderByModel>();

        if (search?.QueryParams == null)
            return orderByList;

        // ① 独立排序通道：queryParams.sortField（联表时配 sortTableAs）。新前端走这里。
        var sortField = search.QueryParams.SortField?.Trim();
        if (!string.IsNullOrWhiteSpace(sortField))
        {
            orderByList.Add(new OrderByModel
            {
                FieldName = QualifyColumn(search.QueryParams.SortTableAs, sortField),
                OrderByType = search.QueryParams.SortDesc ? OrderByType.Desc : OrderByType.Asc
            });
            return orderByList;
        }

        // ② 兼容老前端：把"只有字段名、没有值"的项当排序参数。
        var sortFields = search.QueryParams.FiledParams
            .Where(f => !string.IsNullOrEmpty(f.FiledName))
            // 带值的条件是 where 条件，不参与 ORDER BY；没值型条件（IsNullOrEmpty/IsNot/EqualNull）也不参与。
            // 剩下的“字段名 + 空值”就是纯排序参数（前端点表头时传的那种）。
            .Where(f => string.IsNullOrWhiteSpace(f.FiledValue)
                        && f.ConditionalType is not (ConditionalType.IsNullOrEmpty
                                                     or ConditionalType.IsNot
                                                     or ConditionalType.EqualNull))
            .ToList();

        foreach (var field in sortFields)
        {
            orderByList.Add(new OrderByModel
            {
                // 联表列要保留别名：OrderByModelToSql 是原样拼接 FieldName 的，
                // 丢掉别名会生成裸 "Name" / "Id"，跨表重名时 PostgreSQL 直接报 42702。
                FieldName = QualifyColumn(field.TableAs, field.FiledName),
                OrderByType = field.IsDesc ? OrderByType.Desc : OrderByType.Asc
            });
        }

        return orderByList;
    }

    /// <summary>
    /// 拼「别名.列名」。别名为空时保持裸列名（单表行为不变）。
    /// </summary>
    internal static string QualifyColumn(string? tableAs, string? filedName)
    {
        var name = (filedName ?? string.Empty).Trim();
        var alias = tableAs?.Trim();

        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(alias))
        {
            return name;
        }

        return $"{alias}.{name}";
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
                // 注意：filedType 在 switch 之前已经 ToLower()，这里只能写全小写，
                // 原来的 "rangeDate" 分支永远匹配不到（驼峰已被折叠掉）。
                "rangedate" => ConditionalType.RangeDate,
                _ => ConditionalType.Equal // 默认为等于
            };
        }
    }
}