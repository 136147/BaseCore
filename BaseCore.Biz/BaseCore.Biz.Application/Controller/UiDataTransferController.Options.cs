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
    /// UiDataTransferController 的分部实现：枚举下拉框与 zip 内 XML 处理。
    /// </summary>
    public partial class UiDataTransferController : IDynamicApiController
    {
        #region 枚举下拉框与 zip 内 XML 处理


        /// <summary>一个工作表里要写下拉框的列：sqref（如 <c>G2:G2000</c>）+ 内联列表公式（如 <c>"待审核,正常"</c>）</summary>
        private sealed record DropdownSheet(string SheetName, List<(string SqRef, string Formula)> Columns);

        /// <summary>一条界面带上来的筛选条件（Mode：eq 等值 / like 模糊 / in 集合）</summary>
        private sealed record ExportFilter(string Key, string Column, string Mode, string Value);

        /// <summary>
        /// 字段配了「字典类型」（<see cref="SysImportConfigField.DictType"/>）时，把该字典类型下的字典项
        /// 展开成枚举候选值（<c>值=名称</c>）写回内存副本。
        /// </summary>
        /// <remarks>
        /// 为什么不加一条“候选值来源”分支去改 <see cref="TryMapOption"/>/<see cref="LabelOfOption"/>/下拉框：
        /// 那三处（还有界面筛选项）全都只认 <see cref="SysImportConfigField.Options"/>，
        /// 在这里把字典项展开成同一份文本，模板下拉、导入中文名→存储值、导出存储值→中文名就全部自动生效。
        /// 必须跑在 <see cref="FillEnumOptions"/> 之前：它只在 Options 为空时才按实体枚举补默认值，
        /// 字典来源的优先级更高（用户显式选了字典，就不该被枚举默认值盖掉）。
        /// 查字典用当前请求的租户作用域（全局过滤器），模板页在 BASEDATA 下、租户导入在本租户下，各取各的字典。
        /// </remarks>
        private async Task ApplyDictionaryOptionsAsync(List<SysImportConfigField> fields)
        {
            if (fields.Count == 0)
            {
                return;
            }

            var dictCodes = fields
                .Where(x => !string.IsNullOrWhiteSpace(x.DictType))
                .Select(x => x.DictType!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (dictCodes.Count == 0)
            {
                return;
            }

            try
            {
                // 字典类型表很小（几十行），整表取回来在内存里按编码匹配，避免拼 Contains 的方言差异
                var types = await Db.Queryable<SysParamType>()
                    .Where(x => !x.IsDeleted)
                    .ToListAsync();
                var matched = types
                    .Where(x => dictCodes.Contains(x.Code ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                if (matched.Count == 0)
                {
                    return;
                }

                var typeIds = matched.Select(x => x.Id).ToList();
                var items = await Db.Queryable<SysParam>()
                    .Where(x => !x.IsDeleted && typeIds.Contains(x.MstId))
                    .OrderBy(x => x.Id)
                    .ToListAsync();

                foreach (var field in fields)
                {
                    if (string.IsNullOrWhiteSpace(field.DictType))
                    {
                        continue;
                    }

                    var type = matched.FirstOrDefault(x => string.Equals(x.Code, field.DictType!.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (type is null)
                    {
                        continue;
                    }

                    var options = items
                        .Where(x => x.MstId == type.Id && !string.IsNullOrWhiteSpace(x.Value))
                        .Select(x => $"{x.Value!.Trim()}={x.Name}")
                        .ToList();
                    if (options.Count > 0)
                    {
                        field.Options = string.Join(",", options);
                    }
                }
            }
            catch (Exception ex)
            {
                // 字典只是候选值来源：查不到就退回手输的 Options，不能把模板/导入整条链路拖死
                Console.WriteLine($"[导入导出] 展开数据字典候选值失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 配置里没写「枚举候选值」、而实体属性本身是枚举时，按 <see cref="DescriptionAttribute"/> 自动补一份候选值。
        /// 和界面下拉（UiController.BuildFieldMetas）同源：<c>0=待审核,1=正常</c>。
        /// 补的是内存里的副本，不会回写 SYS_IMPORT_CONFIG。
        /// </summary>
        private void FillEnumOptions(string entityName, List<SysImportConfigField> fields)
        {
            if (fields.Count == 0)
            {
                return;
            }

            try
            {
                var entityType = ResolveEntityType(entityName);
                var entityInfo = Db.EntityMaintenance.GetEntityInfo(entityType);
                foreach (var field in fields)
                {
                    if (!string.IsNullOrWhiteSpace(field.Options))
                    {
                        continue;
                    }

                    var propertyType = FindColumnPropertyType(entityInfo, entityType, field.Column);
                    var underlying = propertyType is null ? null : Nullable.GetUnderlyingType(propertyType) ?? propertyType;
                    if (underlying is null || !underlying.IsEnum)
                    {
                        continue;
                    }

                    var options = BuildEnumOptions(underlying);
                    if (options.Count > 0)
                    {
                        field.Options = string.Join(",", options.Select(x => $"{x.Key}={x.Label}"));
                    }
                }
            }
            catch (Exception ex)
            {
                // 枚举候选值只是“锦上添花”：推导失败不能把模板下载/导入整条链路拖死
                Console.WriteLine($"[导入导出] 自动推导枚举候选值失败（{entityName}）：{ex.Message}");
            }
        }

        /// <summary>配置里的列名（属性名或数据库列名）→ 实体属性类型</summary>
        private static Type? FindColumnPropertyType(EntityInfo entityInfo, Type entityType, string column)
        {
            var matched = entityInfo.Columns.FirstOrDefault(x =>
                string.Equals(x.PropertyName, column, StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase));
            if (matched?.PropertyInfo is not null)
            {
                return matched.PropertyInfo.PropertyType;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
            return entityType.GetProperty(column, flags)?.PropertyType;
        }

        /// <summary>枚举 → (数字值, 中文名)：中文名优先取 <see cref="DescriptionAttribute"/>，没有就用枚举名</summary>
        private static List<(string Key, string Label)> BuildEnumOptions(Type enumType)
        {
            var list = new List<(string, string)>();
            foreach (var value in Enum.GetValues(enumType))
            {
                var name = Enum.GetName(enumType, value) ?? value.ToString() ?? string.Empty;
                var description = enumType.GetField(name)?.GetCustomAttribute<DescriptionAttribute>()?.Description;
                string key;
                try
                {
                    key = Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    // ulong 底层类型超过 long 的范围时退回枚举名，避免整条链路抛异常
                    continue;
                }

                list.Add((key, string.IsNullOrWhiteSpace(description) ? name : description!));
            }

            return list;
        }

        /// <summary>按字段顺序算出“哪一列要下拉”+ 下拉该显示哪些中文名</summary>
        private static DropdownSheet BuildDropdownSheet(string sheetName, List<SysImportConfigField> fields, string? parentTitle, int dataRows = 2000)
        {
            var columns = new List<(string SqRef, string Formula)>();
            // 子表最前面多一列“主表匹配值”，字段从第二列开始
            var startIndex = string.IsNullOrWhiteSpace(parentTitle) ? 0 : 1;
            var lastRow = Math.Max(dataRows, 200);
            for (var i = 0; i < fields.Count; i++)
            {
                var options = ParseOptions(fields[i].Options);
                if (options.Count == 0)
                {
                    continue;
                }

                var labels = options.Select(x => x.Label.Trim()).Where(x => x.Length > 0).ToList();
                // 内联列表的硬限制：整条公式（含引号）不超过 255 字符；名称里带逗号/分号/引号会把列表切坏
                if (labels.Count == 0 || labels.Any(x => x.IndexOfAny(new[] { ',', '，', ';', '；', '"' }) >= 0))
                {
                    continue;
                }

                var literal = string.Join(",", labels);
                if (literal.Length + 2 > 255)
                {
                    continue;
                }

                var letter = ColumnLetter(startIndex + i);
                columns.Add(($"{letter}2:{letter}{lastRow}", $"\"{literal}\""));
            }

            return new DropdownSheet(sheetName, columns);
        }

        /// <summary>0 → A、25 → Z、26 → AA</summary>
        private static string ColumnLetter(int index)
        {
            var letter = string.Empty;
            var value = index + 1;
            while (value > 0)
            {
                var remainder = (value - 1) % 26;
                letter = (char)('A' + remainder) + letter;
                value = (value - 1) / 26;
            }

            return letter;
        }

        /// <summary>
        /// 往已经生成好的 xlsx 里补数据校验（下拉框）。
        /// MiniExcel 不写 dataValidations，这里直接用 ZipArchive 改 sheet xml：
        /// 先按 workbook.xml + workbook.xml.rels 把工作表名映射到 xl/worksheets/sheetN.xml，
        /// 再把 &lt;dataValidations&gt; 插到 CT_Worksheet 规定的位置（&lt;/sheetData&gt; 之后、hyperlinks/pageMargins 之前）。
        /// </summary>
        private static byte[] AddOptionDropdowns(byte[] xlsx, List<DropdownSheet> sheets)
        {
            if (xlsx.Length == 0 || sheets.Count == 0 || sheets.All(x => x.Columns.Count == 0))
            {
                return xlsx;
            }

            using var buffer = new MemoryStream();
            buffer.Write(xlsx, 0, xlsx.Length);
            buffer.Position = 0;

            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                var sheetFiles = MapSheetFiles(archive);
                foreach (var sheet in sheets.Where(x => x.Columns.Count > 0))
                {
                    if (!sheetFiles.TryGetValue(sheet.SheetName, out var entryName))
                    {
                        continue;
                    }

                    var xml = ReadZipEntry(archive, entryName);
                    if (xml.Length == 0)
                    {
                        continue;
                    }

                    var prefix = SheetNamespacePrefix(xml);
                    var block = BuildValidationBlock(prefix, sheet);
                    var index = FindValidationInsertIndex(xml, prefix);
                    WriteZipEntry(archive, entryName, xml.Insert(index, block));
                }
            }

            return buffer.ToArray();
        }

        /// <summary>工作表名 → zip 内部路径（Excel 允许改工作表名，所以不能假设 sheet1 就是第一张表）</summary>
        private static Dictionary<string, string> MapSheetFiles(ZipArchive archive)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var workbook = ReadZipEntry(archive, "xl/workbook.xml");
            var rels = ReadZipEntry(archive, "xl/_rels/workbook.xml.rels");
            if (workbook.Length == 0 || rels.Length == 0)
            {
                return map;
            }

            var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(rels, "<Relationship\\b[^>]*>", RegexOptions.IgnoreCase))
            {
                var id = AttributeOf(match.Value, "Id");
                var target = AttributeOf(match.Value, "Target");
                if (id is not null && target is not null)
                {
                    targets[id] = target;
                }
            }

            foreach (Match match in Regex.Matches(workbook, "<[A-Za-z0-9_.-]+:sheet\\b[^>]*>", RegexOptions.IgnoreCase))
            {
                var name = AttributeOf(match.Value, "name");
                var rid = AttributeOf(match.Value, "r:id");
                if (name is null || rid is null || !targets.TryGetValue(rid, out var target))
                {
                    continue;
                }

                var path = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target.TrimStart('.', '/');
                map[name] = path.Replace("\\", "/").Replace("/./", "/");
            }

            return map;
        }

        /// <summary>取标签里的某个属性值（大小写不敏感，<c>r:id</c> 也认）</summary>
        private static string? AttributeOf(string tag, string name)
        {
            var match = Regex.Match(tag, "\\b" + Regex.Escape(name) + "\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>sheet xml 的命名空间前缀（MiniExcel 写的是 <c>x:</c>，脚本另存的文件可能是别的）</summary>
        private static string SheetNamespacePrefix(string sheetXml)
        {
            var match = Regex.Match(sheetXml, "<([A-Za-z0-9_.-]+):worksheet\\b");
            return match.Success ? match.Groups[1].Value + ":" : string.Empty;
        }

        /// <summary>
        /// &lt;dataValidations&gt; 在 CT_Worksheet 里的位置是固定的：在 sheetData/autoFilter/mergeCells 之后，
        /// 在 hyperlinks/printOptions/pageMargins/drawing 之前。取这几类锚点里最靠前的一个插入。
        /// </summary>
        private static int FindValidationInsertIndex(string sheetXml, string prefix)
        {
            var sheetDataClose = sheetXml.IndexOf("</" + prefix + "sheetData>", StringComparison.OrdinalIgnoreCase);
            var start = sheetDataClose < 0 ? 0 : sheetDataClose;
            var markers = new[]
            {
                "<" + prefix + "hyperlinks",
                "<" + prefix + "printOptions",
                "<" + prefix + "pageMargins",
                "<" + prefix + "pageSetup",
                "<" + prefix + "headerFooter",
                "<" + prefix + "drawing",
                "</" + prefix + "worksheet>"
            };

            var insertAt = sheetXml.Length;
            foreach (var marker in markers)
            {
                var index = sheetXml.IndexOf(marker, start, StringComparison.OrdinalIgnoreCase);
                if (index >= 0 && index < insertAt)
                {
                    insertAt = index;
                }
            }

            return insertAt;
        }

        private static string BuildValidationBlock(string prefix, DropdownSheet sheet)
        {
            var builder = new StringBuilder();
            builder.Append('<').Append(prefix).Append("dataValidations count=\"").Append(sheet.Columns.Count).Append("\">");
            foreach (var (sqRef, formula) in sheet.Columns)
            {
                builder.Append('<').Append(prefix).Append("dataValidation");
                builder.Append(" type=\"list\" allowBlank=\"1\" showInputMessage=\"1\" showErrorMessage=\"1\"");
                builder.Append(" errorTitle=\"").Append(XmlEscape("值不在候选范围内")).Append('"');
                builder.Append(" error=\"").Append(XmlEscape("请从下拉列表里选择（模板里是中文名称，导入时会自动转成对应的值）")).Append('"');
                builder.Append(" sqref=\"").Append(sqRef).Append("\">");
                builder.Append('<').Append(prefix).Append("formula1>").Append(XmlEscape(formula)).Append("</").Append(prefix).Append("formula1>");
                builder.Append("</").Append(prefix).Append("dataValidation>");
            }

            builder.Append("</").Append(prefix).Append("dataValidations>");
            return builder.ToString();
        }

        private static string XmlEscape(string text)
            => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        /// <summary>读 zip 里的文本条目（UTF-8，自动识别 BOM）</summary>
        private static string ReadZipEntry(ZipArchive archive, string name)
        {
            var entry = archive.GetEntry(name);
            if (entry is null)
            {
                return string.Empty;
            }

            using var stream = entry.Open();
            using var reader = new StreamReader(stream, Encoding.UTF8, true);
            return reader.ReadToEnd();
        }

        /// <summary>整条替换 zip 里的文本条目（Update 模式下先删再建，长度不再受原条目的限制）</summary>
        private static void WriteZipEntry(ZipArchive archive, string name, string text)
        {
            archive.GetEntry(name)?.Delete();
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }


        #endregion
    }
}