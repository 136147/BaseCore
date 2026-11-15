using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model;
using Furion;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MiniExcelLibs;
using SqlSugar;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// UiDataTransferController 的分部实现：导入：解析、类型转换、写库。
    /// </summary>
    public partial class UiDataTransferController : IDynamicApiController
    {
        #region 导入：解析、类型转换、写库

        /// <summary>读一个工作表为“列标题 → 值”的行集合，缺列/多余列都忽略</summary>
        private static List<Dictionary<string, object?>> ReadRows(Stream stream, string sheetName, List<string> expectedHeaders, int startRow, List<string> errors)
        {
            var result = new List<Dictionary<string, object?>>();
            IEnumerable<dynamic> rows;
            try
            {
                rows = MiniExcel.Query(stream, useHeaderRow: true, sheetName: sheetName).Cast<dynamic>();
            }
            catch (Exception ex)
            {
                errors.Add($"读取工作表「{sheetName}」失败：{ex.Message}");
                return result;
            }

            var index = startRow;
            foreach (var row in rows)
            {
                index++;
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                var hasValue = false;
                if (row is IDictionary<string, object> map)
                {
                    foreach (var header in expectedHeaders)
                    {
                        if (map.TryGetValue(header, out var value))
                        {
                            dict[header] = value;
                            if (value is not null && !string.IsNullOrWhiteSpace(value.ToString()))
                            {
                                hasValue = true;
                            }
                        }
                    }
                }

                if (hasValue)
                {
                    result.Add(dict);
                }
            }

            return result;
        }

        /// <summary>按配置把一行 Excel 值转成“数据库列 → 值”</summary>
        private static Dictionary<string, object?> ConvertRow(
            string entityName,
            Dictionary<string, DbColumnInfo> columns,
            List<SysImportConfigField> fields,
            Dictionary<string, object?> row,
            int rowNo,
            List<string> errors)
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                var columnInfo = FindColumnInfo(columns, field.Column);
                if (columnInfo is null)
                {
                    errors.Add($"第 {rowNo} 行：实体 {entityName} 上没有字段「{field.Column}」（检查导入配置的字段映射）");
                    continue;
                }

                var column = columnInfo.DbColumnName;
                var raw = row.TryGetValue(field.Title, out var value) ? value : null;
                var text = raw?.ToString()?.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    text = string.IsNullOrWhiteSpace(field.DefaultValue) ? null : field.DefaultValue!.Trim();
                }

                if (string.IsNullOrEmpty(text))
                {
                    if (field.Required)
                    {
                        errors.Add($"第 {rowNo} 行：「{field.Title}」不能为空");
                    }

                    continue;
                }

                // 枚举列：Excel 里填中文名（正常）或枚举名（Normal）都行，先换成值再转换
                if (TryMapOption(field.Options, text!, out var mapped))
                {
                    text = mapped;
                }

                var (converted, ok) = TryConvert(columnInfo, text!);
                if (!ok)
                {
                    errors.Add($"第 {rowNo} 行：「{field.Title}」的值「{text}」无法转换成 {columnInfo.DataType} 类型");
                    continue;
                }

                values[column] = converted;
            }

            // 未映射的 NOT NULL 文本列：给空串会让列表出现“没有名字”的行，宁可在这里拦成明确错误，
            // 也不要把数据库的 23502（null value in column ... violates not-null constraint）直接抛给用户。
            foreach (var info in columns.Values.GroupBy(x => x.DbColumnName).Select(x => x.First()))
            {
                if (info.IsNullable || values.ContainsKey(info.DbColumnName) || IsFrameworkColumn(info.DbColumnName))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(info.DefaultValue))
                {
                    continue;
                }

                var isText = ResolveClrType(info) == typeof(string);
                if (isText)
                {
                    errors.Add($"第 {rowNo} 行：库表必填列「{info.DbColumnName}」没有值（在导入配置里为它映射一列，例如姓名 → userName）");
                }
            }

            // 密码列：Excel 里给的是明文，落库前统一按系统规则哈希；否则导入出来的账号用这个初始密码登不上
            if (values.TryGetValue("password", out var rawPassword) && rawPassword is string plain && !string.IsNullOrWhiteSpace(plain))
            {
                values["password"] = PasswordHelper.HashPassword(plain);
            }

            return values;
        }

        /// <summary>框架自动填充的列（不需要在导入配置里映射）</summary>
        private static bool IsFrameworkColumn(string column)
            => column is "id" or "tenantid" or "orgid" or "createdid" or "createdtime" or "updatedid" or "updatedtime" or "isenabled" or "isdeleted" or "mstid";

        /// <summary>推断列对应的 CLR 类型：优先实体属性类型，取不到时按数据库列类型（DataType）判断</summary>
        private static Type ResolveClrType(DbColumnInfo column)
        {
            if (column.PropertyType is not null)
            {
                return Nullable.GetUnderlyingType(column.PropertyType) ?? column.PropertyType;
            }

            var dbType = (column.DataType ?? string.Empty).ToLowerInvariant();
            if (dbType.Contains("bool"))
            {
                return typeof(bool);
            }

            if (dbType.Contains("time") || dbType.Contains("date"))
            {
                return typeof(DateTime);
            }

            if (dbType.Contains("uuid") || dbType.Contains("uniqueidentifier"))
            {
                return typeof(Guid);
            }

            if (dbType.Contains("char") || dbType.Contains("text") || dbType.Contains("clob"))
            {
                return typeof(string);
            }

            if (dbType.Contains("bigint"))
            {
                return typeof(long);
            }

            if (dbType.Contains("int") || dbType.Contains("serial"))
            {
                return typeof(int);
            }

            if (dbType.Contains("numeric") || dbType.Contains("decimal") || dbType.Contains("money"))
            {
                return typeof(decimal);
            }

            if (dbType.Contains("double") || dbType.Contains("float") || dbType.Contains("real"))
            {
                return typeof(double);
            }

            return typeof(string);
        }

        /// <summary>按目标列类型做转换（空字符串 → null，枚举支持名称与数字，布尔支持 是/否/1/0）</summary>
        private static (object? Value, bool Ok) TryConvert(DbColumnInfo column, string text)
        {
            // 实体的 PropertyType 在“只取库表元数据”时可能为空（GetColumnInfosByTableName 不反查实体），
            // 空的时候必须按数据库列类型推断，否则数字列会被当成文本，落库报 42804（integer vs text）。
            var type = ResolveClrType(column);
            var underlying = type;

            if (underlying == typeof(string))
            {
                return (text, true);
            }

            if (underlying.IsEnum)
            {
                if (int.TryParse(text, out var number))
                {
                    return (Enum.ToObject(underlying, number), true);
                }

                foreach (var name in Enum.GetNames(underlying))
                {
                    if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                    {
                        return (Enum.Parse(underlying, name), true);
                    }
                }

                return (null, false);
            }

            if (underlying == typeof(bool))
            {
                var lowered = text.ToLowerInvariant();
                if (lowered is "1" or "true" or "y" or "yes" or "是" or "启用" or "真")
                {
                    return (true, true);
                }

                if (lowered is "0" or "false" or "n" or "no" or "否" or "禁用" or "假")
                {
                    return (false, true);
                }

                return (null, false);
            }

            if (underlying == typeof(DateTime))
            {
                if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    return (date, true);
                }

                return (null, false);
            }

            if (underlying == typeof(decimal) || underlying == typeof(double) || underlying == typeof(float)
                || underlying == typeof(int) || underlying == typeof(long) || underlying == typeof(short))
            {
                if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
                {
                    return (Convert.ChangeType(number, underlying, CultureInfo.InvariantCulture), true);
                }

                return (null, false);
            }

            if (underlying == typeof(Guid))
            {
                return Guid.TryParse(text, out var guid) ? (guid, true) : (null, false);
            }

            return (Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture), true);
        }

        /// <summary>按属性名或数据库列名找列信息（大小写不敏感；找不到返回 null）</summary>
        private static DbColumnInfo? FindColumnInfo(Dictionary<string, DbColumnInfo> columns, string name)
        {
            if (columns.TryGetValue(name, out var direct))
            {
                return direct;
            }

            return columns.Values.FirstOrDefault(x => string.Equals(x.DbColumnName, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>按属性名或数据库列名找列（大小写不敏感）</summary>
        private static string? FindColumn(Dictionary<string, DbColumnInfo> columns, string name)
        {
            if (columns.TryGetValue(name, out var direct))
            {
                return direct.DbColumnName;
            }

            var matched = columns.Values.FirstOrDefault(x =>
                string.Equals(x.DbColumnName, name, StringComparison.OrdinalIgnoreCase));
            return matched?.DbColumnName;
        }

        /// <summary>实体名 → 真实表名与此表所有列（名字大小写与数据库一致）</summary>
        private (string Table, Dictionary<string, DbColumnInfo> Columns) ResolveTable(string entityName)
        {
            var entityType = ResolveEntityType(entityName);
            var entityInfo = Db.EntityMaintenance.GetEntityInfo(entityType);

            var realTable = Db.DbMaintenance.GetTableInfoList(false)
                .FirstOrDefault(x => string.Equals(x.Name, entityInfo.DbTableName, StringComparison.OrdinalIgnoreCase))
                ?.Name ?? entityInfo.DbTableName;

            var columns = new Dictionary<string, DbColumnInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in Db.DbMaintenance.GetColumnInfosByTableName(realTable, false))
            {
                columns[column.DbColumnName] = column;
                // 实体属性名也登记一份，配置里写哪个都能找到
                var mapped = entityInfo.Columns.FirstOrDefault(x => string.Equals(x.DbColumnName, column.DbColumnName, StringComparison.OrdinalIgnoreCase));
                if (mapped is not null)
                {
                    columns[mapped.PropertyName] = column;
                }
            }

            return (realTable, columns);
        }

        /// <summary>按实体类名在 *.Model.dll 里找类型</summary>
        private static Type ResolveEntityType(string entityName)
        {
            if (string.IsNullOrWhiteSpace(entityName))
            {
                throw Oops.Oh("导入配置没有填写实体类名");
            }

            var assemblies = BaseCore.DBCore.Method.ModelAssemblyLoader.GetModelAssemblies();
            foreach (var assembly in assemblies)
            {
                try
                {
                    var matched = assembly.GetTypes().FirstOrDefault(x =>
                        string.Equals(x.Name, entityName, StringComparison.OrdinalIgnoreCase) && x.IsClass && !x.IsAbstract);
                    if (matched is not null)
                    {
                        return matched;
                    }
                }
                catch (System.Reflection.ReflectionTypeLoadException)
                {
                    // 个别类型加载失败不影响其它类型
                }
            }

            throw Oops.Oh($"找不到实体类「{entityName}」，请检查导入配置");
        }

        /// <summary>按某列的值查已存在的主键（用于判重）</summary>
        private decimal? FindIdByColumn(string table, string column, string value)
            => FindIdByColumn(table, column, value, null, null);

        /// <summary>
        /// 按「某列 = 值（+ 可选的范围列 = 范围值）」查已存在的主键。
        /// </summary>
        /// <remarks>
        /// 子表判重必须带上父键范围：字典编码只在一本字典里唯一，不同字典类型下出现同名编码是正常数据，
        /// 只用 code 判重会把 A 字典的项当成 B 字典的同名项去更新。
        /// </remarks>
        private decimal? FindIdByColumn(string table, string column, string value, string? scopeColumn, object? scopeValue)
        {
            var sql = $"SELECT {Quote("id")} FROM {Quote(table)} WHERE {Quote(column)} = {ParamPrefix}value AND {Quote("isdeleted")} = {BoolLiteral(false)}";
            // 判重值来自 Excel，天生是字符串；如果判重列是数字列（例如用 id / 排序号判重），
            // 直接比 '123' 在 PostgreSQL 会报 42883 numeric = text，这里按列类型转成对应参数值。
            // 文本列保持原样传字符串，免得 CAST 掉索引。
            var parameters = new List<SugarParameter> { new(ParamPrefix + "value", ToColumnValue(table, column, value)) };
            if (!string.IsNullOrWhiteSpace(scopeColumn))
            {
                sql += $" AND {Quote(scopeColumn!)} = {ParamPrefix}scope";
                parameters.Add(new SugarParameter(ParamPrefix + "scope", scopeValue));
            }

            // 判重是“找到就更新”，必须限定在当前租户内：裸 SQL 走不到 SqlSugar 的全局租户过滤器，
            // 少了这一段会把别的租户的同名数据判成“已存在”并直接更新掉。
            sql += TenantScopeSql(parameters);

            sql += LimitClause(1);
            var found = Db.Ado.GetDataTable(sql, parameters);
            if (found.Rows.Count == 0)
            {
                return null;
            }

            return Convert.ToDecimal(found.Rows[0][0], CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 导入用户后补齐租户授权：登录校验 SysTenantUserService.CheckUserHasPermision 只认 SYS_TENANT_USER，
        /// 缺这一行就会出现“导入成功但登不进去（无权限访问租户）”。已存在的不重复插。
        /// </summary>
        private async Task EnsureTenantUserLinksAsync(List<decimal> userIds)
        {
            var tenantCode = HttpContextHelper.TenantId;
            if (string.IsNullOrWhiteSpace(tenantCode) || userIds.Count == 0)
            {
                return;
            }

            var tenantDbId = await Db.Queryable<SysTenant>()
                .ForPlatform()
                .Where(x => x.Code == tenantCode)
                .Select(x => x.Id)
                .FirstAsync();
            if (tenantDbId <= 0)
            {
                return;
            }

            var existed = await Db.Queryable<SysTenantUser>()
                .ForPlatform()
                .Where(x => x.TenantDbId == tenantDbId && !x.IsDeleted)
                .Where(x => userIds.Contains(x.UserId))
                .Select(x => x.UserId)
                .ToListAsync();
            var missing = userIds.Distinct().Where(x => !existed.Contains(x)).ToList();
            if (missing.Count == 0)
            {
                return;
            }

            var table = Quote("sys_tenant_user");
            var columns = new[] { "id", "tenantid", "orgid", "isdeleted", "isenabled", "createdid", "createdtime", "userid", "tenantdbid" };
            var columnSql = string.Join(", ", columns.Select(x => Quote(x)));
            var valueSql = $"{ParamPrefix}p0, {ParamPrefix}p1, {ParamPrefix}p2, {BoolLiteral(false)}, {BoolLiteral(true)}, " +
                           $"{ParamPrefix}p3, {ParamPrefix}p4, {ParamPrefix}p5, {ParamPrefix}p6";
            var sql = $"INSERT INTO {table} ({columnSql}) VALUES ({valueSql})";
            foreach (var userId in missing)
            {
                Db.Ado.ExecuteCommand(sql, new List<SugarParameter>
                {
                    new(ParamPrefix + "p0", YitIdHelper.NextId()),
                    new(ParamPrefix + "p1", tenantCode),
                    new(ParamPrefix + "p2", 1m),
                    new(ParamPrefix + "p3", HttpContextHelper.UserId),
                    new(ParamPrefix + "p4", DateTime.Now),
                    new(ParamPrefix + "p5", userId),
                    new(ParamPrefix + "p6", tenantDbId)
                });
            }
        }
        /// <summary>插入一行（列名来自数据库元数据，值全部参数化；未映射的 NOT NULL 列按类型补默认值）</summary>
        private void InsertRow(string table, Dictionary<string, DbColumnInfo> columns, Dictionary<string, object?> values, decimal id)
        {
            var provided = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["id"] = id,
                ["tenantid"] = HttpContextHelper.TenantId,
                ["orgid"] = 1m,
                ["createdid"] = HttpContextHelper.UserId,
                ["createdtime"] = DateTime.Now,
                ["isenabled"] = true,
                ["isdeleted"] = false
            };

            foreach (var (column, value) in values)
            {
                if (string.Equals(column, "id", StringComparison.OrdinalIgnoreCase) || provided.ContainsKey(column))
                {
                    continue;
                }

                provided[column] = value;
            }

            // 未映射但库上 NOT NULL 的列必须给值，否则数据库直接报 23502；文本列在 ConvertRow 里已拦成“必填未映射”。
            // 库上有默认值的列（例：sys_user.usertype default 0）本次不写，交给数据库自己取默认值——
            // 硬塞一个按 C# 类型猜出来的值会把 integer 列写成 text，PostgreSQL 报 42804。
            foreach (var column in columns.Values.GroupBy(x => x.DbColumnName).Select(x => x.First()))
            {
                if (column.IsNullable || provided.ContainsKey(column.DbColumnName))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(column.DefaultValue))
                {
                    continue;
                }

                provided[column.DbColumnName] = DefaultValueFor(column);
            }

            var columnSql = new List<string>();
            var parameters = new List<SugarParameter>();
            var index = 0;
            foreach (var (column, value) in provided)
            {
                columnSql.Add(Quote(column));
                parameters.Add(new SugarParameter($"{ParamPrefix}p{index++}", value));
            }

            var sql = $"INSERT INTO {Quote(table)} ({string.Join(", ", columnSql)}) VALUES ({string.Join(", ", parameters.Select(x => x.ParameterName))})";
            Db.Ado.ExecuteCommand(sql, parameters);
        }

        /// <summary>NOT NULL 列缺失时的兜底值：数字 0、布尔 false、时间取当前、文本空串</summary>
        /// <remarks>
        /// 库表元数据（GetColumnInfosByTableName）不一定带得出 PropertyType，缺省时按数据库列类型判断；
        /// 不能一律当文本给空串——PostgreSQL 会直接报 42804: column "xxx" is of type integer but expression is of type text。
        /// </remarks>
        private static object DefaultValueFor(DbColumnInfo column)
        {
            var type = ResolveClrType(column);
            if (type == typeof(bool))
            {
                return false;
            }

            if (type == typeof(DateTime))
            {
                return DateTime.Now;
            }

            if (type == typeof(Guid))
            {
                return Guid.Empty;
            }

            if (type.IsEnum)
            {
                return Enum.ToObject(type, 0);
            }

            if (type == typeof(string))
            {
                return string.Empty;
            }

            return type.IsValueType ? Activator.CreateInstance(type)! : string.Empty;
        }
        /// <summary>更新一行（只更新配置里给出的列 + 审计字段）</summary>
        private void UpdateRow(string table, Dictionary<string, object?> values, decimal id)
        {
            var sets = new List<string>();
            var parameters = new List<SugarParameter>
            {
                new(ParamPrefix + "id", id),
                new(ParamPrefix + "updatedid", HttpContextHelper.UserId),
                new(ParamPrefix + "updatedtime", DateTime.Now)
            };

            var index = 0;
            foreach (var (column, value) in values)
            {
                if (string.Equals(column, "id", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                sets.Add($"{Quote(column)} = {ParamPrefix}p{index++}");
                parameters.Add(new SugarParameter($"{ParamPrefix}p{index - 1}", value));
            }

            sets.Add($"{Quote("updatedid")} = {ParamPrefix}updatedid");
            sets.Add($"{Quote("updatedtime")} = {ParamPrefix}updatedtime");
            // 更新同样要带租户范围：id 来自 FindIdByColumn，但这条 SQL 是裸 SQL，
            // 万一判重逻辑以后被放宽（比如平台账号跨租户匹配），这里也不能把别人的行改掉。
            var whereScope = TenantScopeSql(parameters);
            var sql = $"UPDATE {Quote(table)} SET {string.Join(", ", sets)} WHERE {Quote("id")} = {ParamPrefix}id{whereScope}";
            Db.Ado.ExecuteCommand(sql, parameters);
        }

        /// <summary>
        /// 当前请求的数据可见范围（租户隔离），返回形如 <c> AND ("tenantid" IS NULL OR "tenantid" = '' OR "tenantid" = @tenantScope)</c> 的片段。
        /// </summary>
        /// <remarks>
        /// 这里必须和 <c>BaseCore.DBCore.Domain.Method.ConnInit.DBAopInit</c> 里的全局租户过滤器**完全一致**：
        /// 只有「不是平台身份 + 有租户上下文 + 开了 UseGlobalTenantFilter」三者同时成立才限定租户，
        /// 并且允许 <c>TenantId</c> 为空的行（菜单、字典等全局共享数据）。
        /// 原因：导入导出里的判重/更新/导出都是裸 SQL（<c>Db.Ado</c>），走不到 SqlSugar 的全局过滤器，
        /// 不加这段就会出现「租户 A 导入时把租户 B 的同名数据改了」「平台账号导出时把所有租户的数据混进一个文件」。
        /// </remarks>
        private string TenantScopeSql(List<SugarParameter> parameters, string table = "")
        {
            var tenantId = HttpContextHelper.TenantId;
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!AppSettingsConfigHelper.UseGlobalTenantFilter
                || isPlatformUser
                || string.IsNullOrWhiteSpace(tenantId))
            {
                return string.Empty;
            }

            var column = string.IsNullOrWhiteSpace(table) ? Quote("tenantid") : $"{Quote(table)}.{Quote("tenantid")}";
            parameters.Add(new SugarParameter(ParamPrefix + "tenantScope", tenantId));
            return $" AND ({column} IS NULL OR {column} = '' OR {column} = {ParamPrefix}tenantScope)";
        }

        /// <summary>
        /// 把界面传上来的条件解析成「列名 + 模式 + 值」。
        /// </summary>
        /// <remarks>
        /// 值有三种写法：<c>值</c> / <c>eq:值</c>（等值）、<c>like:值</c>（模糊）、<c>in:1,2,3</c>（集合）。
        /// 界面固定会带模式前缀；老调用方（测试脚本、第三方）只给值也按等值处理，行为不变。
        /// 只切第一个冒号，所以关键字里带冒号（用户搜「in:abc」）不会被误判成模式。
        /// </remarks>
        private static List<(string Key, string Mode, string Value)> ParseFilters(Dictionary<string, string?>? filters)
        {
            var result = new List<(string, string, string)>();
            if (filters is null)
            {
                return result;
            }

            foreach (var (rawKey, rawValue) in filters)
            {
                if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(rawValue))
                {
                    continue;
                }

                var mode = "eq";
                var text = rawValue.Trim();
                var index = text.IndexOf(':');
                if (index > 0)
                {
                    var prefix = text[..index].Trim().ToLowerInvariant();
                    if (prefix is "eq" or "like" or "in")
                    {
                        mode = prefix;
                        text = text[(index + 1)..].Trim();
                    }
                }

                if (text.Length == 0)
                {
                    continue;
                }

                // 左右结构没选中节点时界面会传 0：这时候不能当成“筛选 id = 0”，否则导出一个空文件
                if (mode == "eq" && text is "0" or "-1")
                {
                    continue;
                }

                result.Add((rawKey.Trim(), mode, text));
            }

            return result;
        }

        #endregion
    }
}