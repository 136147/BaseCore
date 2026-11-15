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
    /// UiDataTransferController 的分部实现：导出：筛选、SQL 方言、样式修正。
    /// </summary>
    public partial class UiDataTransferController : IDynamicApiController
    {
        #region 导出：筛选、SQL 方言、样式修正

        /// <summary>
        /// 把「界面传上来的条件」对应到某张表的真实列名：
        /// 配置/界面里写的是属性名（mstId），拼接 SQL 必须用数据库里的列名（mstid），
        /// 否则 PostgreSQL 把 "mstId" 当成大小写敏感的另一个列名，直接报 column does not exist。
        /// </summary>
        private static List<ExportFilter> ToColumnFilters(
            List<(string Key, string Mode, string Value)> filters,
            Dictionary<string, DbColumnInfo> columns)
        {
            var list = new List<ExportFilter>();
            foreach (var (key, mode, value) in filters)
            {
                if (!columns.TryGetValue(key, out var info))
                {
                    continue;
                }

                list.Add(new ExportFilter(key, info.DbColumnName, mode, value));
            }

            return list;
        }

        /// <summary>
        /// 把条件拼成 SQL 的 <c>AND</c> 片段（等值 / 模糊 / 集合）。
        /// </summary>
        /// <remarks>
        /// 一律拿 <c>CAST(列 AS TEXT)</c> 去比：界面传上来的 id 是字符串，直接写
        /// <c>"mstid" = '866…'</c>，PostgreSQL 会报 42883 operator does not exist: numeric = text。
        /// 模糊查询用 <c>LOWER(列) LIKE LOWER(@p)</c> 而不是 <c>ILIKE</c>：ILIKE 只有 PostgreSQL 有，
        /// 这样写 MySQL / SqlServer 也一致。
        /// </remarks>
        private string BuildWhere(
            string where,
            IReadOnlyList<ExportFilter> filters,
            List<SugarParameter> parameters,
            string prefix)
        {
            for (var i = 0; i < filters.Count; i++)
            {
                var filter = filters[i];
                var text = ColumnAsText(filter.Column);
                if (string.Equals(filter.Mode, "like", StringComparison.Ordinal))
                {
                    var name = $"{ParamPrefix}{prefix}{i}";
                    parameters.Add(new SugarParameter(name, $"%{filter.Value}%"));
                    where += $" AND LOWER({text}) LIKE LOWER({name})";
                    continue;
                }

                if (string.Equals(filter.Mode, "in", StringComparison.Ordinal))
                {
                    var values = filter.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (values.Length == 0)
                    {
                        continue;
                    }

                    var names = new List<string>(values.Length);
                    for (var j = 0; j < values.Length; j++)
                    {
                        var name = $"{ParamPrefix}{prefix}{i}_{j}";
                        parameters.Add(new SugarParameter(name, values[j]));
                        names.Add(name);
                    }

                    where += $" AND {text} IN ({string.Join(",", names)})";
                    continue;
                }

                var equalName = $"{ParamPrefix}{prefix}{i}";
                parameters.Add(new SugarParameter(equalName, filter.Value));
                where += $" AND {text} = {equalName}";
            }

            return where;
        }

        /// <summary>
        /// 把一个「文本形式的判重值」按目标列的类型转成相应参数值（数字列转 decimal，其余原样）。
        /// 用法见 <see cref="FindIdByColumn(string,string,string)"/>：Excel 里的值都是字符串。
        /// </summary>
        private object ToColumnValue(string table, string column, string value)
        {
            var info = Db.DbMaintenance.GetColumnInfosByTableName(table, false)
                .FirstOrDefault(x => string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase));
            var dataType = info?.DataType?.ToLowerInvariant() ?? string.Empty;
            // 布尔列（Excel 里的“是/否”）按布尔传；Oracle 的 NUMBER 也可能存 0/1，但那要看列语义，
            // 这里只把确定的数值类型当数字，其余原样传字符串（PG 的 numeric = text 由 ColumnAsText 兜底）。
            var numeric = dataType.Contains("int") || dataType.Contains("numeric") || dataType.Contains("decimal")
                || dataType.Contains("serial") || dataType.Contains("real") || dataType.Contains("double")
                || dataType.Contains("number") || dataType.Contains("float") || dataType.Contains("money");
            if (numeric && decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
            {
                return number;
            }

            return value;
        }

        /// <summary>
        /// 把界面传上来的筛选条件（都是字符串）跟某一列比较时，先把这个列转成文本再比。
        /// 直接写 <c>"mstid" = '866...'</c> 在 PostgreSQL 会报 42883 operator does not exist: numeric = text，
        /// 界面上的「左侧选中的字典 id」正是这种情况。
        /// </summary>
        private string ColumnAsText(string column)
        {
            var dbType = Db.CurrentConnectionConfig.DbType;
            return dbType switch
            {
                SqlSugar.DbType.MySql or SqlSugar.DbType.MySqlConnector => $"CAST({Quote(column)} AS CHAR)",
                SqlSugar.DbType.SqlServer => $"CAST({Quote(column)} AS NVARCHAR(100))",
                // Oracle 没有 TEXT 类型，转文本用 TO_CHAR（数字/日期都能转，NUMBER 也走这里）
                SqlSugar.DbType.Oracle => $"TO_CHAR({Quote(column)})",
                _ => $"CAST({Quote(column)} AS TEXT)"
            };
        }

        /// <summary>按当前数据库类型加标识符引号</summary>
        private string Quote(string name)
        {
            var dbType = Db.CurrentConnectionConfig.DbType;
            return dbType switch
            {
                SqlSugar.DbType.MySql or SqlSugar.DbType.MySqlConnector => $"`{name}`",
                SqlSugar.DbType.SqlServer => $"[{name}]",
                _ => $"\"{name}\""
            };
        }

        /// <summary>布尔字面量：只有 PostgreSQL 有 true/false，其余数据库（SQL Server / Oracle / SQLite / MySQL）用 1/0</summary>
        private string BoolLiteral(bool value)
        {
            var dbType = Db.CurrentConnectionConfig.DbType;
            return dbType == SqlSugar.DbType.PostgreSQL ? (value ? "true" : "false") : (value ? "1" : "0");
        }

        /// <summary>参数前缀：Oracle 用冒号，其余数据库用 @（写死 @ 在 Oracle 上会报“无效字符”）</summary>
        private string ParamPrefix => Db.CurrentConnectionConfig.DbType == SqlSugar.DbType.Oracle ? ":" : "@";

        /// <summary>
        /// 取前 n 行：SQL Server 用 <c>SELECT TOP n</c>（要写在 SELECT 后面，所以是前缀），
        /// Oracle 用 <c>FETCH FIRST n ROWS ONLY</c>（12c+），其余数据库用 <c>LIMIT n</c>。
        /// 以前写死的 <c>LIMIT</c> 在 SQL Server / Oracle 上都是语法错误。
        /// </summary>
        private string SelectTopPrefix(int maxRows)
            => Db.CurrentConnectionConfig.DbType == SqlSugar.DbType.SqlServer ? $"TOP {maxRows} " : string.Empty;

        /// <summary>与 <see cref="SelectTopPrefix(int)"/> 配套的行数限制子句（SQL Server 返回空串，它用 TOP）</summary>
        private string LimitClause(int maxRows) => Db.CurrentConnectionConfig.DbType switch
        {
            SqlSugar.DbType.SqlServer => string.Empty,
            SqlSugar.DbType.Oracle => $" FETCH FIRST {maxRows} ROWS ONLY",
            _ => $" LIMIT {maxRows}"
        };


        /// <summary>自定义的日期时间格式 id（Excel 内置 14~22 是短日期/短时间，会藏掉时分秒）</summary>
        private const int ExportDateTimeFormatId = 164;

        private const string ExportDateTimeFormat = "yyyy-mm-dd hh:mm:ss";

        /// <summary>
        /// 导出文件后处理。MiniExcel 生成的样式有两处不满足业务要求：
        /// 1）值为空的单元格用的是 0 号样式（borderId=0），导出的空数据行看起来没有表格线；
        /// 2）日期/时间列用 Excel 内置 14 号格式（短日期），时间部分被隐藏。
        /// 这里直接改 xl/styles.xml：给 0 号样式补上数据列同款细边框、把日期格式换成带时分秒的自定义格式。
        /// </summary>
        private static byte[] ApplyExportStyle(byte[] xlsx)
        {
            if (xlsx.Length == 0)
            {
                return xlsx;
            }

            using var buffer = new MemoryStream();
            buffer.Write(xlsx, 0, xlsx.Length);
            buffer.Position = 0;

            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                if (archive.GetEntry("xl/styles.xml") is null)
                {
                    return xlsx;
                }

                var xml = ReadZipEntry(archive, "xl/styles.xml");
                if (xml.Length == 0)
                {
                    return xlsx;
                }

                var updated = NormalizeExportStyles(xml);
                if (!string.Equals(updated, xml, StringComparison.Ordinal))
                {
                    WriteZipEntry(archive, "xl/styles.xml", updated);
                }
            }

            return buffer.ToArray();
        }

        /// <summary>把 styles.xml 里的 0 号样式补边框、日期格式改成带时分秒</summary>
        private static string NormalizeExportStyles(string xml)
        {
            var rootMatch = Regex.Match(xml, "<\\?xml[^>]*\\?>(?:\\s*)<(\\w+:)?styleSheet", RegexOptions.IgnoreCase);
            var prefix = rootMatch.Success && rootMatch.Groups[1].Success ? rootMatch.Groups[1].Value : string.Empty;

            // ① numFmts 里补一条自定义格式
            if (!xml.Contains($"numFmtId=\"{ExportDateTimeFormatId}\"", StringComparison.Ordinal))
            {
                xml = AddExportNumberFormat(xml, prefix, rootMatch);
            }

            // ② cellXfs：0 号样式补边框、日期格式换成自定义 id
            var cellXfsOpen = $"<{prefix}cellXfs";
            var cellXfsClose = $"</{prefix}cellXfs>";
            var cellXfsIdx = xml.IndexOf(cellXfsOpen, StringComparison.OrdinalIgnoreCase);
            var cellXfsEndIdx = cellXfsIdx >= 0 ? xml.IndexOf(cellXfsClose, cellXfsIdx, StringComparison.OrdinalIgnoreCase) : -1;
            if (cellXfsIdx < 0 || cellXfsEndIdx < 0)
            {
                return xml;
            }

            var dataBorderId = ResolveDataBorderId(ref xml, prefix);
            var headEnd = xml.IndexOf('>', cellXfsIdx);
            var bodyStart = headEnd + 1;
            var body = xml.Substring(bodyStart, cellXfsEndIdx - bodyStart);

            var xfRegex = new Regex($"<{Regex.Escape(prefix)}xf\\b[^>]*>", RegexOptions.IgnoreCase);
            var dateFormatIds = new[] { "14", "15", "16", "17", "22" };
            body = xfRegex.Replace(body, match =>
            {
                var tag = match.Value;

                var borderMatch = Regex.Match(tag, "borderId=\"(\\d+)\"", RegexOptions.IgnoreCase);
                if (borderMatch.Success && borderMatch.Groups[1].Value == "0" && dataBorderId > 0)
                {
                    tag = Regex.Replace(tag, "borderId=\"\\d+\"", $"borderId=\"{dataBorderId}\"", RegexOptions.IgnoreCase);
                    tag = SetApplyFlag(tag, "applyBorder");
                }

                var numFmtMatch = Regex.Match(tag, "numFmtId=\"(\\d+)\"", RegexOptions.IgnoreCase);
                if (numFmtMatch.Success && dateFormatIds.Contains(numFmtMatch.Groups[1].Value))
                {
                    tag = Regex.Replace(tag, "numFmtId=\"\\d+\"", $"numFmtId=\"{ExportDateTimeFormatId}\"", RegexOptions.IgnoreCase);
                    tag = SetApplyFlag(tag, "applyNumberFormat");
                }

                return tag;
            });

            return xml.Substring(0, bodyStart) + body + xml.Substring(cellXfsEndIdx);
        }

        /// <summary>在 numFmts 里追加自定义日期时间格式（兼容自闭合与空节点两种写法）</summary>
        private static string AddExportNumberFormat(string xml, string prefix, Match rootMatch)
        {
            var numFmtEntry = $"<{prefix}numFmt numFmtId=\"{ExportDateTimeFormatId}\" formatCode=\"{ExportDateTimeFormat}\" />";
            var numFmtsOpen = $"<{prefix}numFmts";
            var numFmtsIdx = xml.IndexOf(numFmtsOpen, StringComparison.OrdinalIgnoreCase);
            if (numFmtsIdx < 0)
            {
                var insertAt = rootMatch.Success ? rootMatch.Index + rootMatch.Length : 0;
                return xml.Insert(insertAt, $"{numFmtsOpen} count=\"1\">{numFmtEntry}</{prefix}numFmts>");
            }

            var numFmtsClose = $"</{prefix}numFmts>";
            var closeIdx = xml.IndexOf(numFmtsClose, numFmtsIdx, StringComparison.OrdinalIgnoreCase);
            if (closeIdx < 0)
            {
                // 自闭合写法：<x:numFmts count="0" />
                var tagEnd = xml.IndexOf('>', numFmtsIdx);
                var tagLength = tagEnd - numFmtsIdx + 1;
                return xml.Remove(numFmtsIdx, tagLength)
                    .Insert(numFmtsIdx, $"{numFmtsOpen} count=\"1\">{numFmtEntry}</{prefix}numFmts>");
            }

            var updated = xml.Insert(closeIdx, numFmtEntry);
            var openTagEnd = updated.IndexOf('>', numFmtsIdx);
            var openTag = updated.Substring(numFmtsIdx, openTagEnd - numFmtsIdx + 1);
            var countMatch = Regex.Match(openTag, "count=\"(\\d+)\"", RegexOptions.IgnoreCase);
            if (countMatch.Success && int.TryParse(countMatch.Groups[1].Value, out var count))
            {
                var newTag = Regex.Replace(openTag, "count=\"\\d+\"", $"count=\"{count + 1}\"", RegexOptions.IgnoreCase);
                updated = updated.Remove(numFmtsIdx, openTag.Length).Insert(numFmtsIdx, newTag);
            }

            return updated;
        }

        /// <summary>取数据列在用的边框 id（没有就补一条细边框），供空单元格复用</summary>
        private static int ResolveDataBorderId(ref string xml, string prefix)
        {
            var bordersOpen = $"<{prefix}borders";
            var bordersClose = $"</{prefix}borders>";
            var bordersIdx = xml.IndexOf(bordersOpen, StringComparison.OrdinalIgnoreCase);
            if (bordersIdx < 0)
            {
                return 0;
            }

            var closeIdx = xml.IndexOf(bordersClose, bordersIdx, StringComparison.OrdinalIgnoreCase);
            var openTagEnd = xml.IndexOf('>', bordersIdx);
            if (closeIdx < 0 || openTagEnd < 0 || openTagEnd > closeIdx)
            {
                return 0;
            }

            var bodyStart = openTagEnd + 1;
            var body = xml.Substring(bodyStart, closeIdx - bodyStart);
            var borderCount = Regex.Matches(body, $"<{Regex.Escape(prefix)}border\\b", RegexOptions.IgnoreCase).Count;
            // 0 号边框是 Excel 的“无边框”模板，1 号起才是真实边框（MiniExcel 生成的 1 号就是细边框）
            if (borderCount > 1)
            {
                return 1;
            }

            var thin = $"<{prefix}border><{prefix}left style=\"thin\"><{prefix}color rgb=\"FFB7C0CC\" /></{prefix}left>"
                + $"<{prefix}right style=\"thin\"><{prefix}color rgb=\"FFB7C0CC\" /></{prefix}right>"
                + $"<{prefix}top style=\"thin\"><{prefix}color rgb=\"FFB7C0CC\" /></{prefix}top>"
                + $"<{prefix}bottom style=\"thin\"><{prefix}color rgb=\"FFB7C0CC\" /></{prefix}bottom>"
                + $"<{prefix}diagonal /></{prefix}border>";
            var updated = xml.Insert(closeIdx, thin);

            var openTag = updated.Substring(bordersIdx, openTagEnd - bordersIdx + 1);
            var countMatch = Regex.Match(openTag, "count=\"(\\d+)\"", RegexOptions.IgnoreCase);
            if (countMatch.Success)
            {
                var newTag = Regex.Replace(openTag, "count=\"\\d+\"", $"count=\"{borderCount + 1}\"", RegexOptions.IgnoreCase);
                updated = updated.Remove(bordersIdx, openTag.Length).Insert(bordersIdx, newTag);
            }

            xml = updated;
            return borderCount;
        }

        /// <summary>把 applyXxx="0"/缺失 改成 "1"（样式里边框/数字格式必须显式 apply 才生效）</summary>
        private static string SetApplyFlag(string tag, string attribute)
        {
            var pattern = $"{attribute}=\"(?:0|false)\"";
            if (Regex.IsMatch(tag, pattern, RegexOptions.IgnoreCase))
            {
                return Regex.Replace(tag, pattern, $"{attribute}=\"1\"", RegexOptions.IgnoreCase);
            }

            if (Regex.IsMatch(tag, $"{attribute}=\"", RegexOptions.IgnoreCase))
            {
                return tag;
            }

            var closeIndex = tag.LastIndexOf('>');
            if (closeIndex <= 0)
            {
                return tag;
            }

            var beforeClose = tag.Substring(0, closeIndex).TrimEnd();
            var selfClosing = beforeClose.EndsWith("/", StringComparison.Ordinal);
            var insertAt = selfClosing ? tag.LastIndexOf('/') : closeIndex;
            var spaced = tag.Insert(insertAt, $" {attribute}=\"1\"");
            return spaced.Replace("  ", " ").Replace(" />", " />");
        }


        #endregion
    }
}