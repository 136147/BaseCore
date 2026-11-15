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
    /// UiDataTransferController 的分部实现：配置加载与行映射。
    /// </summary>
    public partial class UiDataTransferController : IDynamicApiController
    {
        #region 配置加载与行映射


        /// <summary>按编码取配置（含主表字段、可选子表配置与字段）</summary>
        private async Task<(SysImportConfig Config, List<SysImportConfigField> Fields, SysImportConfig? DetailConfig, List<SysImportConfigField> DetailFields)> LoadConfigAsync(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                throw Oops.Oh("请先选择导入配置");
            }

            var config = await Db.Queryable<SysImportConfig>()
                .Where(x => !x.IsDeleted && x.Code == code && x.Type == 0)
                .FirstAsync()
                ?? throw Oops.Oh($"导入配置「{code}」不存在，或不是主表配置");

            var fields = await Db.Queryable<SysImportConfigField>()
                .Where(x => !x.IsDeleted && x.MstId == config.Id)
                .OrderBy(x => x.OrderNo)
                .ToListAsync();

            if (fields.Count == 0)
            {
                throw Oops.Oh($"导入配置「{code}」还没有配置字段映射");
            }

            // 字段映射的列名写错时以前是“静默丢弃”（flowedColumns 只过滤不报错），
            // 用户会看到“导入成功、更新 3 行”，实际上那一列根本没落库。这里提前校验到列级别。
            var masterColumns = ResolveTable(config.Entity).Columns;
            var badColumns = fields
                .Where(x => !string.IsNullOrWhiteSpace(x.Column) && !masterColumns.ContainsKey(x.Column!))
                .Select(x => x.Column!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (badColumns.Count > 0)
            {
                throw Oops.Oh($"导入配置「{code}」的字段映射里有实体 {config.Entity} 上不存在的列：{string.Join("、", badColumns)}，请到导入配置页修正");
            }

            // 同一主表实体配了多套子表映射时，原来是无排序的 FirstAsync（取到哪套不保证），
            // 现按「最近创建 → Id」固定取一套，避免同一次导入在不同请求里换子表配置。
            var detailConfig = await Db.Queryable<SysImportConfig>()
                .Where(x => !x.IsDeleted && x.Type == 1 && x.ParentEntity == config.Entity)
                .OrderBy(x => x.CreatedTime, OrderByType.Desc)
                .OrderBy(x => x.Id, OrderByType.Desc)
                .FirstAsync();

            var detailFields = detailConfig is null
                ? []
                : await Db.Queryable<SysImportConfigField>()
                    .Where(x => !x.IsDeleted && x.MstId == detailConfig.Id)
                    .OrderBy(x => x.OrderNo)
                    .ToListAsync();

            if (detailConfig is not null && detailFields.Count > 0)
            {
                var detailColumns = ResolveTable(detailConfig.Entity).Columns;
                var badDetailColumns = detailFields
                    .Where(x => !string.IsNullOrWhiteSpace(x.Column) && !detailColumns.ContainsKey(x.Column!))
                    .Select(x => x.Column!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (badDetailColumns.Count > 0)
                {
                    throw Oops.Oh($"导入配置「{detailConfig.Code}」的字段映射里有实体 {detailConfig.Entity} 上不存在的列：{string.Join("、", badDetailColumns)}，请到导入配置页修正");
                }
            }

            // 候选值有两种来源：①字段映射里选了「字典类型」→ 按字典项展开（优先级更高）；
            // ②没选字典也没手输 → 按实体枚举自动补全。
            // 模板下拉、导入「中文名→存储值」、导出「存储值→中文名」都只认 field.Options，所以在这里统一。
            await ApplyDictionaryOptionsAsync(fields);
            if (detailConfig is not null)
            {
                await ApplyDictionaryOptionsAsync(detailFields);
            }

            // 枚举列没配候选值时按实体枚举自动补全：模板/导出才有下拉框，导入才能把中文名换回数字
            FillEnumOptions(config.Entity, fields);
            if (detailConfig is not null)
            {
                FillEnumOptions(detailConfig.Entity, detailFields);
            }

            return (config, fields, detailConfig, detailFields);
        }

        /// <summary>下载文件名的主干：菜单名称（界面传的 Title）→ 配置名称 → 配置编码</summary>
        private static string FileBaseName(string? title, SysImportConfig config)
        {
            var name = title;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = config.Name;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                name = config.Code;
            }

            // 文件名里不能出现路径分隔符等非法字符
            var cleaned = new string((name ?? string.Empty)
                .Where(ch => ch is not ('\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
                .ToArray())
                .Trim();
            return string.IsNullOrEmpty(cleaned) ? "导入导出" : cleaned;
        }

        /// <summary>
        /// 解析枚举候选值（形如 <c>0=待审核,1=正常</c>）：把 Excel 里的中文名/枚举名换回实际存储值。
        /// 也接受用户直接填值本身（填 1 就原样返回 true 不匹配，交给后面的类型转换）。
        /// </summary>
        private static bool TryMapOption(string? options, string text, out string value)
        {
            value = text;
            foreach (var (key, label) in ParseOptions(options))
            {
                if (string.Equals(label, text, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, text, StringComparison.OrdinalIgnoreCase))
                {
                    value = key;
                    return true;
                }
            }

            return false;
        }

        /// <summary>导出方向：存储值 → 中文名（没有配置候选值或没命中时返回 null，调用方保留原值）</summary>
        private static string? LabelOfOption(string? options, string? rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return null;
            }

            foreach (var (key, label) in ParseOptions(options))
            {
                if (string.Equals(key, rawValue!.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return label;
                }
            }

            return null;
        }

        /// <summary>把 <c>0=待审核,1=正常</c> 这类文本解析成 (值, 名称) 列表（也支持冒号分隔）</summary>
        private static List<(string Key, string Label)> ParseOptions(string? options)
        {
            var list = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(options))
            {
                return list;
            }

            foreach (var part in options.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var index = part.IndexOf('=');
                if (index < 0)
                {
                    index = part.IndexOf(':');
                }

                if (index <= 0)
                {
                    continue;
                }

                var key = part[..index].Trim();
                var label = part[(index + 1)..].Trim();
                if (key.Length > 0 && label.Length > 0)
                {
                    list.Add((key, label));
                }
            }

            return list;
        }

        /// <summary>表头行：键是 Excel 列标题；子表多一列“主表匹配值”</summary>
        private static Dictionary<string, object> HeaderRow(List<SysImportConfigField> fields, string? parentTitle)
        {
            var row = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(parentTitle))
            {
                row[parentTitle!] = string.Empty;
            }

            foreach (var field in fields)
            {
                row[field.Title] = string.Empty;
            }

            return row;
        }

        /// <summary>导出一行：Excel 列标题 → 数据库值</summary>
        private static Dictionary<string, object> RowFromData(
            Dictionary<string, DbColumnInfo> columns,
            DataRow row,
            List<SysImportConfigField> fields,
            string? parentTitle,
            string parentValue = "")
        {
            var result = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(parentTitle))
            {
                result[parentTitle!] = parentValue;
            }

            foreach (var field in fields)
            {
                var column = FindColumn(columns, field.Column);
                var raw = column is not null && row.Table.Columns.Contains(column) ? row[column] : null;
                // 敏感列（导出开关关掉，例如初始密码）：表头保留、值一律留空，
                // 别让「用户信息导出」把密码明文带出系统。
                if (!field.ExportEnabled)
                {
                    result[field.Title] = string.Empty;
                    continue;
                }

                // 枚举列：导出时把数字换回中文名（0 → 待审核），用户在 Excel 里看到的是可读文本
                var text = LabelOfOption(field.Options, raw?.ToString());
                result[field.Title] = text ?? raw ?? string.Empty;
            }

            return result;
        }

        /// <summary>主表 id → 关联键（子表导出时用来回填“主表匹配值”列）</summary>
        private static Dictionary<string, string> BuildMasterKeyMap(DataTable masterData, Dictionary<string, DbColumnInfo> columns, SysImportConfig config)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var matchColumn = FindColumn(columns, config.MatchField ?? "code");
            if (matchColumn is null)
            {
                return map;
            }

            foreach (DataRow row in masterData.Rows)
            {
                var id = Convert.ToString(row["id"], CultureInfo.InvariantCulture) ?? string.Empty;
                var key = Convert.ToString(row[matchColumn], CultureInfo.InvariantCulture) ?? string.Empty;
                if (!string.IsNullOrEmpty(id))
                {
                    map[id] = key;
                }
            }

            return map;
        }


        #endregion
    }
}