using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using SqlSugar;
using SugarDbType = SqlSugar.DbType;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表执行器：把「数据集 + 参数 + 调用方上下文」跑成一份 <see cref="ReportRunResult"/>
/// </summary>
/// <remarks>
/// 只负责执行，不负责权限判定（是否允许跨租户由调用方在 <see cref="ReportQueryContext.AllowCrossTenant"/> 里声明）。
/// 三种数据集共用这一条出口，后续报表运行页、导出、订阅都复用它。
/// </remarks>
public interface IReportRunner : IScoped
{
    /// <summary>
    /// 执行数据集
    /// </summary>
    /// <param name="dataset">数据集定义</param>
    /// <param name="request">运行请求（参数 / 租户范围 / 分页）</param>
    /// <param name="context">调用方上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<ReportRunResult> ExecuteAsync(SysReportDataset dataset, ReportRunRequest request, ReportQueryContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// 报表执行器实现
/// </summary>
public class ReportRunner : IReportRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>默认每页行数</summary>
    private const int DefaultPageSize = 50;

    /// <summary>每页行数硬上限</summary>
    private const int MaxPageSize = 5000;

    private readonly ISqlSugarClient _db;

    /// <summary>
    /// 构造函数：注入当前请求作用域的 SqlSugar 客户端（全局租户过滤器按当前身份生效）
    /// </summary>
    public ReportRunner(ISqlSugarClient db)
    {
        _db = db;
    }

    /// <inheritdoc />
    public async Task<ReportRunResult> ExecuteAsync(SysReportDataset dataset, ReportRunRequest request, ReportQueryContext context, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = new ReportRunResult();

        if (dataset is null)
        {
            return Fail("数据集不存在。");
        }

        var parameterDefs = ParseParameterDefs(dataset.ParamDef);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in parameterDefs)
        {
            var value = request.Params.TryGetValue(def.Name, out var provided) && !string.IsNullOrWhiteSpace(provided)
                ? provided
                : def.DefaultValue;

            if (def.Required && string.IsNullOrWhiteSpace(value))
            {
                return Fail($"参数「{def.Label ?? def.Name}」不能为空。");
            }

            values[def.Name] = value;
        }

        // 未声明的参数也允许传（SQL 里可能直接用），但系统参数以服务层注入为准，防止前端伪造身份
        foreach (var pair in request.Params)
        {
            if (!values.ContainsKey(pair.Key))
            {
                values[pair.Key] = pair.Value;
            }
        }

        var rowLimit = Math.Clamp(dataset.RowLimit <= 0 ? 1000 : dataset.RowLimit, 1, Math.Max(1, context.MaxRows));
        var timeout = Math.Clamp(dataset.TimeoutSeconds <= 0 ? 30 : dataset.TimeoutSeconds, 1, 600);

        // 列筛选 / 排序：列名来自前端回传，一律当不可信输入——安全标识符才用，其余（含 __tenant 这类运行时列）走内存过滤
        var filters = NormalizeFilters(request.Filters, request.FilterItems);
        var orderBy = ReportSqlGuard.IsSafeIdentifier(request.OrderBy) ? request.OrderBy!.Trim() : null;
        var sqlFilters = filters.Where(x => !IsRuntimeColumn(x.Field)).ToList();
        var memoryFilters = filters.Where(x => IsRuntimeColumn(x.Field)).ToList();
        var sqlOrderBy = orderBy is null || IsRuntimeColumn(orderBy) ? null : orderBy;
        var memoryOrderBy = sqlOrderBy is null ? orderBy : null;

        if (dataset.DatasetType is (int)ReportDatasetTypeEnum.LocalSql or (int)ReportDatasetTypeEnum.ExternalSql)
        {
            if (!ReportSqlGuard.Validate(dataset.SqlText, out var guardMessage))
            {
                return Fail(guardMessage);
            }
        }

        var tenantCodes = ResolveTenantCodes(dataset, context, out var tenantError);
        if (tenantError is not null)
        {
            return Fail(tenantError);
        }

        try
        {
            List<ReportColumnOutDto> columns;
            List<List<object?>> rows;
            bool truncated;

            switch (dataset.DatasetType)
            {
                case (int)ReportDatasetTypeEnum.LocalSql:
                case (int)ReportDatasetTypeEnum.ExternalSql:
                {
                    var tenant = string.IsNullOrWhiteSpace(tenantCodes.FirstOrDefault()) ? context.TenantId : tenantCodes[0];
                    var clientInfo = await ResolveSqlClientAsync(dataset, cancellationToken);
                    if (clientInfo.Error is not null)
                    {
                        return Fail(clientInfo.Error);
                    }

                    try
                    {
                        var multiTenant = tenantCodes.Count > 1;
                        var allColumns = new List<ReportColumnOutDto>();
                        var allRows = new List<List<object?>>();
                        var anyTruncated = false;

                        foreach (var code in tenantCodes)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var parameters = BuildSqlParameters(parameterDefs, values, code, context, dataset);
                            var (tenantColumns, tenantRows, tenantTruncated) = await QueryAsync(
                                clientInfo.Client!, dataset.SqlText!, parameters, rowLimit, timeout,
                                sqlFilters, sqlOrderBy, request.Descending, cancellationToken);

                            anyTruncated |= tenantTruncated;

                            if (allColumns.Count == 0)
                            {
                                if (multiTenant)
                                {
                                    allColumns.Add(new ReportColumnOutDto { Field = "__tenant", Label = "租户", IsNumeric = false });
                                }

                                allColumns.AddRange(tenantColumns);
                            }

                            foreach (var row in tenantRows)
                            {
                                if (multiTenant)
                                {
                                    row.Insert(0, code);
                                }

                                allRows.Add(row);
                            }

                            if (multiTenant && allRows.Count > rowLimit + 1)
                            {
                                anyTruncated = true;
                                break;
                            }
                        }

                        columns = allColumns;
                        rows = allRows;
                        truncated = anyTruncated;
                        break;
                    }
                    finally
                    {
                        clientInfo.Dispose?.Invoke();
                    }
                }

                case (int)ReportDatasetTypeEnum.HttpApi:
                {
                    var httpValues = new Dictionary<string, string?>(values, StringComparer.OrdinalIgnoreCase)
                    {
                        ["tenantId"] = context.TenantId,
                        ["tenantCode"] = context.TenantId,
                        ["tenantIds"] = string.Join(",", tenantCodes)
                    };

                    var httpResult = await ReportHttpExecutor.ExecuteAsync(dataset, httpValues, timeout, rowLimit, cancellationToken);
                    columns = httpResult.Columns;
                    rows = httpResult.Rows;
                    truncated = httpResult.Truncated;

                    // HttpApi 数据集取回来就是内存表：筛选/排序在内存里按同一语义做，前端不需要区分数据集类型
                    ApplyInMemory(columns, rows, filters, orderBy, request.Descending);
                    break;
                }

                default:
                    return Fail($"不支持的数据集类型：{dataset.DatasetType}。");
            }

            // SQL 数据集已经在 SQL 里筛过一遍，这里只补那些只能在内存里处理的运行期列（如跨租户的 __tenant）
            if (dataset.DatasetType is not (int)ReportDatasetTypeEnum.HttpApi)
            {
                ApplyInMemory(columns, rows, memoryFilters, memoryOrderBy, request.Descending);
            }

            var total = rows.Count;
            var pageIndex = Math.Max(1, request.PageIndex);
            var pageSize = request.PageSize > 0 ? Math.Min(request.PageSize, MaxPageSize) : DefaultPageSize;

            if (!request.All)
            {
                rows = rows.Skip((pageIndex - 1) * pageSize).Take(pageSize).ToList();
            }

            result.Ok = true;
            result.Columns = columns;
            result.Rows = rows;
            result.Total = total;
            result.Truncated = truncated;
            result.PageIndex = request.All ? 1 : pageIndex;
            result.PageSize = request.All ? total : pageSize;
            return result;
        }
        catch (OperationCanceledException)
        {
            return Fail("报表执行已取消或超时。");
        }
        catch (Exception ex)
        {
            return Fail("报表执行失败：" + Describe(ex));
        }
        finally
        {
            stopwatch.Stop();
            result.ElapsedMs = stopwatch.ElapsedMilliseconds;
        }
    }

    /// <summary>
    /// 解析参数定义（坏 JSON 不炸，返回空定义并让 SQL 用未声明参数）
    /// </summary>
    private static List<ReportParamDef> ParseParameterDefs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ReportParamDef>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 计算本次要跑哪些租户编码
    /// </summary>
    private static List<string> ResolveTenantCodes(SysReportDataset dataset, ReportQueryContext context, out string? error)
    {
        error = null;

        if (!context.AllowCrossTenant || !dataset.CrossTenant)
        {
            return string.IsNullOrWhiteSpace(context.TenantId) ? [] : [context.TenantId];
        }

        var codes = context.TenantIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
        {
            error = "跨租户报表必须选择至少一个租户。";
            return [];
        }

        if (codes.Count > context.MaxTenants)
        {
            error = $"一次最多跨 {context.MaxTenants} 个租户，请缩小范围。";
            return [];
        }

        return codes;
    }

    /// <summary>
    /// 构造 SQL 参数：声明参数 + 系统参数（系统参数覆盖同名输入）
    /// </summary>
    private static List<SugarParameter> BuildSqlParameters(
        List<ReportParamDef> defs,
        Dictionary<string, string?> values,
        string tenantCode,
        ReportQueryContext context,
        SysReportDataset dataset)
    {
        var parameters = new List<SugarParameter>();

        foreach (var def in defs)
        {
            values.TryGetValue(def.Name, out var raw);
            parameters.Add(new SugarParameter("@" + def.Name, NormalizeValue(raw, def.Type)));
        }

        // SQL 里用到但没有声明的参数也带上（值取请求里传的）
        foreach (var pair in values)
        {
            if (defs.Any(x => string.Equals(x.Name, pair.Key, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            parameters.Add(new SugarParameter("@" + pair.Key, pair.Value));
        }

        parameters.Add(new SugarParameter("@tenantId", tenantCode));
        parameters.Add(new SugarParameter("@tenantCode", tenantCode));
        parameters.Add(new SugarParameter("@userId", context.UserId));
        parameters.Add(new SugarParameter("@account", context.Account));
        parameters.Add(new SugarParameter("@now", context.Now));
        return parameters;
    }

    /// <summary>
    /// 按参数类型把字符串转成合适的 CLR 值（转换失败保留原文，让数据库报出具体错误）
    /// </summary>
    private static object? NormalizeValue(string? raw, int type)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return type switch
        {
            (int)ReportParamTypeEnum.Int => long.TryParse(raw, out var longValue) ? longValue : raw,
            (int)ReportParamTypeEnum.Decimal => decimal.TryParse(raw, out var decimalValue) ? decimalValue : raw,
            (int)ReportParamTypeEnum.Boolean => bool.TryParse(raw, out var boolValue) ? boolValue : raw,
            (int)ReportParamTypeEnum.Date or (int)ReportParamTypeEnum.DateTime =>
                DateTime.TryParse(raw, out var dateValue) ? dateValue : raw,
            _ => raw
        };
    }

    /// <summary>
    /// 决定用哪个 SqlSugar 客户端执行：本地库直接用请求作用域的客户端，外部库按连接配置新建
    /// </summary>
    private async Task<(ISqlSugarClient? Client, Action? Dispose, string? Error)> ResolveSqlClientAsync(SysReportDataset dataset, CancellationToken cancellationToken)
    {
        if (dataset.DatasetType == (int)ReportDatasetTypeEnum.LocalSql)
        {
            return (_db, null, null);
        }

        if (dataset.DataSourceId is null or <= 0)
        {
            return (null, null, "外部库数据集必须选择数据库连接。");
        }

        var connection = await _db.Queryable<SysDbConnection>()
            .WithTenant()
            .Where(x => x.Id == dataset.DataSourceId!.Value)
            .FirstAsync();

        if (connection is null)
        {
            return (null, null, "外部数据库连接不存在，或者不属于当前租户。");
        }

        if (!connection.IsEnabled)
        {
            return (null, null, $"外部数据库连接「{connection.Name}」已停用。");
        }

        var plain = DbConnectionCipher.TryDecrypt(connection.ConnectionString);
        if (string.IsNullOrWhiteSpace(plain))
        {
            return (null, null, "外部数据库连接字符串为空或无法解密（密钥可能已变更），请重新保存连接配置。");
        }

        var client = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = plain,
            DbType = ToSugarDbType(connection.DbType),
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute
        });

        cancellationToken.ThrowIfCancellationRequested();
        return (client, client.Dispose, null);
    }

    /// <summary>
    /// 执行一条只读查询：只读事务 + 超时 + 行数截断，结束后一律回滚。
    /// 有列筛选/排序时在外面套一层 <c>SELECT * FROM (…) bc_report WHERE … ORDER BY …</c>，
    /// 这样「表头下的查询行」是**带条件重新查库**，而不是只筛当前页。
    /// </summary>
    private static async Task<(List<ReportColumnOutDto> Columns, List<List<object?>> Rows, bool Truncated)> QueryAsync(
        ISqlSugarClient client,
        string sql,
        List<SugarParameter> parameters,
        int rowLimit,
        int timeoutSeconds,
        List<ReportFilter> filters,
        string? orderBy,
        bool descending,
        CancellationToken cancellationToken)
    {
        var dbType = client.CurrentConnectionConfig.DbType;
        var (whereSql, extraParameters) = BuildFilterSql(filters, dbType);
        var orderSql = BuildOrderSql(orderBy, descending, dbType);
        var limitedSql = ReportSqlGuard.WrapQuery(sql, dbType, whereSql, orderSql, rowLimit + 1);

        if (extraParameters.Count > 0)
        {
            parameters = [.. parameters, .. extraParameters];
        }

        var previousTimeout = client.Ado.CommandTimeOut;

        client.Ado.CommandTimeOut = timeoutSeconds;
        try
        {
            await client.Ado.BeginTranAsync();
            try
            {
                if (dbType == SugarDbType.PostgreSQL)
                {
                    await client.Ado.ExecuteCommandAsync("SET TRANSACTION READ ONLY");
                }

                cancellationToken.ThrowIfCancellationRequested();

                var table = await client.Ado.GetDataTableAsync(limitedSql, parameters);

                var columns = new List<ReportColumnOutDto>();
                foreach (DataColumn column in table.Columns)
                {
                    columns.Add(new ReportColumnOutDto
                    {
                        Field = column.ColumnName,
                        Label = column.ColumnName,
                        IsNumeric = IsNumericType(column.DataType)
                    });
                }

                var rows = new List<List<object?>>(table.Rows.Count);
                foreach (DataRow row in table.Rows)
                {
                    var values = new List<object?>(table.Columns.Count);
                    foreach (var value in row.ItemArray)
                    {
                        values.Add(value is DBNull ? null : value);
                    }

                    rows.Add(values);
                }

                var truncated = rows.Count > rowLimit;
                if (truncated)
                {
                    rows.RemoveRange(rowLimit, rows.Count - rowLimit);
                }

                return (columns, rows, truncated);
            }
            finally
            {
                await client.Ado.RollbackTranAsync();
            }
        }
        finally
        {
            client.Ado.CommandTimeOut = previousTimeout;
        }
    }

    /// <summary>列筛选条数上限（多了会拼出很长的 WHERE，也失去意义）</summary>
    private const int MaxFilters = 20;

    /// <summary>关键字长度上限（按字符截断，避免整段粘贴进来）</summary>
    private const int MaxKeywordLength = 200;

    /// <summary>运行期才有的伪列：跨租户查询时插在最前面的租户编码列，SQL 里不存在</summary>
    private const string RuntimeTenantColumn = "__tenant";

    /// <summary>是否运行期伪列（只能在内存里筛/排）</summary>
    private static bool IsRuntimeColumn(string? field)
        => string.Equals(field, RuntimeTenantColumn, StringComparison.OrdinalIgnoreCase);

    /// <summary>一条规整过的列条件：字段 + 操作符 + 值（区间还有终点）</summary>
    /// <remarks>操作符只有 contains / eq / dateFrom / dateTo / between / numFrom / numTo / numBetween 这几种</remarks>
    private readonly record struct ReportFilter(string Field, string Operator, string Value, string? Value2);

    /// <summary>
    /// 规整前端传来的列筛选：<see cref="ReportRunRequest.Filters"/>（老的单值模糊）与
    /// <see cref="ReportRunRequest.FilterItems"/>（按控件类型的结构化条件）合并；
    /// 只留安全标识符 + 非空值，最多 <see cref="MaxFilters"/> 条。
    /// </summary>
    private static List<ReportFilter> NormalizeFilters(
        Dictionary<string, string?>? legacy,
        List<ReportFilterItem>? items)
    {
        var list = new List<ReportFilter>();

        if (legacy is not null)
        {
            foreach (var pair in legacy)
            {
                Add(pair.Key, "contains", pair.Value, null);
            }
        }

        if (items is not null)
        {
            foreach (var item in items)
            {
                Add(item.Field, item.Operator, item.Value, item.Value2);
            }
        }

        return list;

        void Add(string? field, string? op, string? value, string? value2)
        {
            if (list.Count >= MaxFilters || !ReportSqlGuard.IsSafeIdentifier(field))
            {
                return;
            }

            var first = TrimKeyword(value);
            var second = TrimKeyword(value2);
            var normalized = op?.Trim().ToLowerInvariant() switch
            {
                "eq" or "in" => "eq",
                "between" => first is null
                    ? "dateTo"
                    : (second is null ? "dateFrom" : "between"),
                "numgte" => "numFrom",
                "numlte" => "numTo",
                "numbetween" => first is null
                    ? "numTo"
                    : (second is null ? "numFrom" : "numBetween"),
                _ => "contains"
            };

            if (first is null && second is null)
            {
                return;
            }

            list.Add(new ReportFilter(field!.Trim(), normalized, first ?? string.Empty, second));
        }

        static string? TrimKeyword(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();
            return trimmed.Length > MaxKeywordLength ? trimmed[..MaxKeywordLength] : trimmed;
        }
    }

    /// <summary>
    /// 拼列筛选的 WHERE 片段与参数。
    /// 文本 / 等值 / 日期一律把列 <c>CAST</c> 成文本再比较（结果列类型由数据集 SQL 决定，直接拿字符串跟时间列比在 PostgreSQL 上会报类型错误）；
    /// 数字区间用数值参数跟原始列比较（按文本比会把 9 排到 10 后面）。
    /// </summary>
    private static (string? Where, List<SugarParameter> Parameters) BuildFilterSql(
        List<ReportFilter> filters,
        SugarDbType dbType)
    {
        if (filters.Count == 0)
        {
            return (null, []);
        }

        var parts = new List<string>(filters.Count);
        var parameters = new List<SugarParameter>(filters.Count);
        // PostgreSQL 的 ILIKE 才是不区分大小写；MySQL 默认排序规则已不区分，其余用 LIKE 即可
        var likeOperator = dbType == SugarDbType.PostgreSQL ? "ILIKE" : "LIKE";

        for (var index = 0; index < filters.Count; index++)
        {
            var filter = filters[index];
            var text = ReportSqlGuard.CastAsText(filter.Field, dbType);
            var quoted = ReportSqlGuard.QuoteIdentifier(filter.Field, dbType);
            var parameter = "@bc_f" + index;
            var parameter2 = parameter + "_to";
            var end = filter.Value2 ?? filter.Value;

            switch (filter.Operator)
            {
                case "eq":
                {
                    var values = SplitFilterValues(filter.Value);
                    if (values.Length == 0)
                    {
                        break;
                    }

                    if (values.Length == 1)
                    {
                        parts.Add($"{text} {likeOperator} {parameter} ESCAPE '\\'");
                        parameters.Add(new SugarParameter(parameter, EscapeLikeKeyword(values[0])));
                        break;
                    }

                    var ors = new List<string>(values.Length);
                    for (var i = 0; i < values.Length; i++)
                    {
                        var name = parameter + "_" + i;
                        ors.Add($"{text} {likeOperator} {name} ESCAPE '\\'");
                        parameters.Add(new SugarParameter(name, EscapeLikeKeyword(values[i])));
                    }

                    parts.Add("(" + string.Join(" OR ", ors) + ")");
                    break;
                }

                case "dateFrom":
                    parts.Add($"{text} >= {parameter}");
                    parameters.Add(new SugarParameter(parameter, filter.Value));
                    break;

                case "dateTo":
                    parts.Add($"{text} <= {parameter}");
                    parameters.Add(new SugarParameter(parameter, PadEndOfDay(end)));
                    break;

                case "between":
                    parts.Add($"{text} >= {parameter} AND {text} <= {parameter2}");
                    parameters.Add(new SugarParameter(parameter, filter.Value));
                    parameters.Add(new SugarParameter(parameter2, PadEndOfDay(end)));
                    break;

                case "numFrom":
                    if (!TryParseFilterNumber(filter.Value, out var numFrom))
                    {
                        break;
                    }

                    parts.Add($"{quoted} >= {parameter}");
                    parameters.Add(new SugarParameter(parameter, numFrom));
                    break;

                case "numTo":
                    if (!TryParseFilterNumber(end, out var numTo))
                    {
                        break;
                    }

                    parts.Add($"{quoted} <= {parameter}");
                    parameters.Add(new SugarParameter(parameter, numTo));
                    break;

                case "numBetween":
                    if (!TryParseFilterNumber(filter.Value, out var numStart) || !TryParseFilterNumber(end, out var numEnd))
                    {
                        break;
                    }

                    parts.Add($"{quoted} >= {parameter} AND {quoted} <= {parameter2}");
                    parameters.Add(new SugarParameter(parameter, numStart));
                    parameters.Add(new SugarParameter(parameter2, numEnd));
                    break;

                default:
                    parts.Add($"{text} {likeOperator} {parameter} ESCAPE '\\'");
                    parameters.Add(new SugarParameter(parameter, "%" + EscapeLikeKeyword(filter.Value) + "%"));
                    break;
            }
        }

        return parts.Count == 0 ? (null, []) : (string.Join(" AND ", parts), parameters);
    }

    /// <summary>等值条件里多值用逗号分隔（下拉多选）</summary>
    private static string[] SplitFilterValues(string value)
        => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>只到天的日期终点补成当天最后一刻，否则 <c>&lt;= '2026-11-16'</c> 排不掉带时分秒的行</summary>
    private static string PadEndOfDay(string value)
        => value.Length == 10 && value[4] == '-' && value[7] == '-'
            ? value + " 23:59:59"
            : value;

    /// <summary>数字条件：认不出数字就当这条条件没填</summary>
    private static bool TryParseFilterNumber(string? value, out decimal number)
        => decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out number);

    /// <summary>拼 ORDER BY 片段（列名已校验过，这里再引号转义）</summary>
    private static string? BuildOrderSql(string? orderBy, bool descending, SugarDbType dbType)
        => string.IsNullOrWhiteSpace(orderBy)
            ? null
            : $"{ReportSqlGuard.QuoteIdentifier(orderBy, dbType)} {(descending ? "DESC" : "ASC")}";

    /// <summary>LIKE 关键字的通配符转义（配合 SQL 里的 ESCAPE '\'）</summary>
    private static string EscapeLikeKeyword(string keyword)
        => keyword.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>
    /// 内存过滤 + 排序（HttpApi 数据集、以及 <see cref="RuntimeTenantColumn"/> 这类运行期列）
    /// </summary>
    private static void ApplyInMemory(
        List<ReportColumnOutDto> columns,
        List<List<object?>> rows,
        List<ReportFilter> filters,
        string? orderBy,
        bool descending)
    {
        if (columns.Count == 0 || rows.Count == 0)
        {
            return;
        }

        var active = new List<(int Index, ReportFilter Filter)>();
        foreach (var filter in filters)
        {
            var index = columns.FindIndex(column => string.Equals(column.Field, filter.Field, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                active.Add((index, filter));
            }
        }

        if (active.Count > 0)
        {
            rows.RemoveAll(row =>
            {
                foreach (var (index, filter) in active)
                {
                    if (!MatchesInMemory(index < row.Count ? row[index] : null, filter))
                    {
                        return true;
                    }
                }

                return false;
            });
        }

        if (string.IsNullOrWhiteSpace(orderBy))
        {
            return;
        }

        var orderIndex = columns.FindIndex(column => string.Equals(column.Field, orderBy, StringComparison.OrdinalIgnoreCase));
        if (orderIndex < 0)
        {
            return;
        }

        rows.Sort((left, right) =>
        {
            var result = CompareCell(left, right, orderIndex);
            return descending ? -result : result;
        });
    }

    /// <summary>
    /// 内存里判断一列是否命中一条条件（HttpApi 数据集与运行期伪列用；语义与 SQL 那边保持一致）
    /// </summary>
    private static bool MatchesInMemory(object? cell, ReportFilter filter)
    {
        var text = Convert.ToString(cell, CultureInfo.InvariantCulture) ?? string.Empty;
        var end = filter.Value2 ?? filter.Value;

        switch (filter.Operator)
        {
            case "eq":
                return SplitFilterValues(filter.Value).Any(value => string.Equals(text, value, StringComparison.OrdinalIgnoreCase));

            case "dateFrom":
                return string.Compare(text, filter.Value, StringComparison.OrdinalIgnoreCase) >= 0;

            case "dateTo":
                return string.Compare(text, PadEndOfDay(end), StringComparison.OrdinalIgnoreCase) <= 0;

            case "between":
                return string.Compare(text, filter.Value, StringComparison.OrdinalIgnoreCase) >= 0
                       && string.Compare(text, PadEndOfDay(end), StringComparison.OrdinalIgnoreCase) <= 0;

            case "numFrom":
                return TryParseFilterNumber(text, out var numFrom) && TryParseFilterNumber(filter.Value, out var numFromValue) && numFrom >= numFromValue;

            case "numTo":
                return TryParseFilterNumber(text, out var numTo) && TryParseFilterNumber(end, out var numToValue) && numTo <= numToValue;

            case "numBetween":
                return TryParseFilterNumber(text, out var numBetween)
                       && TryParseFilterNumber(filter.Value, out var numStart)
                       && TryParseFilterNumber(end, out var numEnd)
                       && numBetween >= numStart && numBetween <= numEnd;

            default:
                return text.IndexOf(filter.Value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>比较两行的同一列：两边都是数值就按数值比，否则按文本比</summary>
    private static int CompareCell(List<object?> left, List<object?> right, int index)
    {
        var leftValue = index < left.Count ? left[index] : null;
        var rightValue = index < right.Count ? right[index] : null;

        if (TryToDecimal(leftValue, out var leftNumber) && TryToDecimal(rightValue, out var rightNumber))
        {
            return leftNumber.CompareTo(rightNumber);
        }

        return string.Compare(
            Convert.ToString(leftValue, CultureInfo.InvariantCulture) ?? string.Empty,
            Convert.ToString(rightValue, CultureInfo.InvariantCulture) ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>数值/可解析成数值的单元格取值（用于内存排序）</summary>
    private static bool TryToDecimal(object? value, out decimal number)
    {
        number = 0;
        if (value is null || value is DBNull)
        {
            return false;
        }

        if (value is decimal dec)
        {
            number = dec;
            return true;
        }

        if (value is bool || value is DateTime || value is string)
        {
            return decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out number);
        }

        try
        {
            number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// 是否数值列
    /// </summary>
    private static bool IsNumericType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying == typeof(byte) || underlying == typeof(sbyte)
               || underlying == typeof(short) || underlying == typeof(ushort)
               || underlying == typeof(int) || underlying == typeof(uint)
               || underlying == typeof(long) || underlying == typeof(ulong)
               || underlying == typeof(float) || underlying == typeof(double)
               || underlying == typeof(decimal);
    }

    /// <summary>
    /// 界面上的数据库类型 → SqlSugar 的 <see cref="SqlSugar.DbType"/>
    /// </summary>
    private static SugarDbType ToSugarDbType(string? dbType)
    {
        return dbType switch
        {
            "SqlServer" => SugarDbType.SqlServer,
            "MySql" => SugarDbType.MySql,
            "Oracle" => SugarDbType.Oracle,
            "SQLite" => SugarDbType.Sqlite,
            _ => SugarDbType.PostgreSQL
        };
    }

    /// <summary>
    /// 把异常链整理成一句人话（与数据库连接测试同一口径）
    /// </summary>
    private static string Describe(Exception ex)
    {
        var message = ex.GetBaseException().Message;
        if (string.IsNullOrWhiteSpace(message))
        {
            return "未知错误。";
        }

        message = message.Replace("\r", " ").Replace("\n", " ").Trim();
        return message.Length > 300 ? message[..300] : message;
    }

    /// <summary>
    /// 失败结果
    /// </summary>
    private static ReportRunResult Fail(string message)
    {
        return new ReportRunResult { Ok = false, Message = message };
    }
}
