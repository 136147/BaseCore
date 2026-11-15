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
    /// Excel 导入导出（基于 MiniExcel），支持主子表
    /// </summary>
    /// <remarks>
    /// 设计要点：
    /// ① 一张工作表 ↔ 一个实体的映射写在 <c>SYS_IMPORT_CONFIG</c> + <c>SYS_IMPORT_CONFIG_FIELD</c> 里，
    ///    客户现场改列名/必填/顺序不用改代码；
    /// ② 主子表：主表配置 <c>Type=0</c>，子表配置 <c>Type=1</c> 并用 <c>ParentEntity</c> 指回主表，
    ///    子表 Excel 里通过 <c>ParentKeyTitle</c> 那一列携带主表的 <c>ParentMatchField</c> 值建立关联；
    /// ③ 导入先做全量校验，任何一行出错就整批回滚（事务），不会出现“导了一半”的半成品数据；
    /// ④ 判重字段命中时按 <c>AllowUpdate</c> 决定覆盖还是跳过。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "导入导出", Description = "Excel 导入导出（支持主子表）")]
    public partial class UiDataTransferController : IDynamicApiController
    {
        private readonly ISqlSugarClient Db;

        /// <summary>
        /// 构造注入。原先用主构造函数写法，拆成 partial 后各分部拿不到参数，统一改成字段。
        /// </summary>
        public UiDataTransferController(ISqlSugarClient Db)
        {
            this.Db = Db;
        }

        private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>
        /// 可用的导入配置（含字段映射）
        /// </summary>
        [HttpPost]
        public async Task<List<ImportConfigView>> Configs()
        {
            var configs = await Db.Queryable<SysImportConfig>()
                .Where(x => !x.IsDeleted && x.IsEnabled)
                .OrderBy(x => x.Id)
                .ToListAsync();

            // 平台身份的数据作用域不是租户（TenantId 为空），按租户过滤后一条配置都查不到，
            // 前端就会认为“这个实体支持模板/导入”（拿不到配置时按钮默认显示），平台操作日志页因此错了。
            // 平台侧退回模板租户（BASEDATA）的那份配置：它是所有租户的基线，正好表达“平台支持哪些操作”。
            if (configs.Count == 0)
            {
                configs = await Db.Queryable<SysImportConfig>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && x.IsEnabled && x.TenantId == TenantInitService.TemplateTenantCode)
                    .OrderBy(x => x.Id)
                    .ToListAsync();
            }
            else if (configs.Select(x => x.TenantId).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            {
                // 平台身份查询不带租户过滤，会把所有租户的同名配置都捞出来（界面上表现为重复行）。
                // 同一份配置优先用模板租户（BASEDATA）的，其余租户的忽略。
                configs = configs
                    .GroupBy(x => (x.Entity, x.Type, x.ParentEntity))
                    .Select(g => g.FirstOrDefault(x => string.Equals(x.TenantId, TenantInitService.TemplateTenantCode, StringComparison.OrdinalIgnoreCase)) ?? g.First())
                    .OrderBy(x => x.Type)
                    .ThenBy(x => x.Id)
                    .ToList();
            }

            var configIds = configs.Select(x => x.Id).ToList();
            var fields = configIds.Count == 0
                ? new List<SysImportConfigField>()
                : await Db.Queryable<SysImportConfigField>()
                    .Where(x => !x.IsDeleted && configIds.Contains(x.MstId))
                    .OrderBy(x => x.OrderNo)
                    .ToListAsync();

            // 界面上的筛选下拉也认 Options：这里把「字典类型」展开成候选值，前端不用再查一次字典
            await ApplyDictionaryOptionsAsync(fields);

            return configs.Select(config => new ImportConfigView
            {
                Id = config.Id,
                Code = config.Code ?? string.Empty,
                Name = config.Name ?? string.Empty,
                Entity = config.Entity,
                SheetName = config.SheetName,
                Type = config.Type,
                ParentEntity = config.ParentEntity,
                ParentField = config.ParentField,
                ParentMatchField = config.ParentMatchField,
                ParentKeyTitle = config.ParentKeyTitle,
                MatchField = config.MatchField,
                AllowUpdate = config.AllowUpdate,
                ShowButtons = config.ShowButtons,
                ImportEnabled = config.ImportEnabled,
                ExportEnabled = config.ExportEnabled,
                Remark = config.Remark,
                Fields = fields.Where(f => f.MstId == config.Id)
                    .Select(f => new ImportFieldView
                    {
                        Id = f.Id,
                        MstId = f.MstId,
                        Column = f.Column,
                        Title = f.Title,
                        Required = f.Required,
                        OrderNo = f.OrderNo,
                        DefaultValue = f.DefaultValue,
                        Options = f.Options,
                        DictType = f.DictType,
                        ExportEnabled = f.ExportEnabled
                    })
                    .ToList()
            }).ToList();
        }

        /// <summary>
        /// 下载导入模板（主表一张表，有子表配置时再加一张）
        /// </summary>
        /// <remarks>
        /// 枚举列（实体属性是枚举，或配置里写了「枚举候选值」）在模板里写成 Excel 下拉框，
        /// 用户只能选中文名；导入时再按同一份候选值换回数字落库。
        /// 下拉框不是 MiniExcel 的能力，保存后用 ZipArchive 直接往 sheet xml 里补 &lt;dataValidations&gt;。
        /// </remarks>
        [HttpPost]
        public async Task<IActionResult> Template(ImportConfigRequest request)
        {
            var (config, fields, detailConfig, detailFields) = await LoadConfigAsync(request?.Code);
            var sheets = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                [config.SheetName] = new List<Dictionary<string, object>> { HeaderRow(fields, null) }
            };

            if (detailConfig is not null)
            {
                sheets[detailConfig.SheetName] = new List<Dictionary<string, object>> { HeaderRow(detailFields, detailConfig.ParentKeyTitle) };
            }

            using var stream = new MemoryStream();
            await MiniExcel.SaveAsAsync(stream, sheets, excelType: ExcelType.XLSX, printHeader: true);

            var dropdowns = new List<DropdownSheet> { BuildDropdownSheet(config.SheetName, fields, null) };
            if (detailConfig is not null)
            {
                dropdowns.Add(BuildDropdownSheet(detailConfig.SheetName, detailFields, detailConfig.ParentKeyTitle));
            }

            var bytes = AddOptionDropdowns(stream.ToArray(), dropdowns);
            // 文件名用菜单名称（界面传上来的页面标题），不再用表名/实体编码
            return new FileContentResult(bytes, ExcelContentType) { FileDownloadName = $"{FileBaseName(request?.Title, config)}模板.xlsx" };
        }

        /// <summary>
        /// 导出数据（按导入配置的列映射，主子表一起导出到同一个文件）
        /// </summary>
        /// <remarks>
        /// 导出必须跟界面「当前的上下文」一致：左右结构选中某本字典、上下结构选中某条主表记录时，
        /// 界面上只看得到那一块数据，导出的文件也应当只有那一块（以及子表里对应的明细）。
        /// 界面把这些条件放在 <c>ImportConfigRequest.Filters</c> 里传上来，列名按实体各自匹配：
        /// 主表有的列筛主表，只有子表有的列（例如数据字典的 <c>mstId</c>）就把主表限定成
        /// 「它的明细命中筛选条件的那几条」，再按这些主表 id 导出对应明细。
        /// </remarks>
        [HttpPost]
        public async Task<IActionResult> Export(ImportConfigRequest request)
        {
            const int maxRows = 5000;
            var (config, fields, detailConfig, detailFields) = await LoadConfigAsync(request?.Code);
            var (masterTable, masterColumns) = ResolveTable(config.Entity);
            var conditions = ParseFilters(request?.Filters);

            var detailTable = string.Empty;
            var detailColumns = new Dictionary<string, DbColumnInfo>(StringComparer.OrdinalIgnoreCase);
            string? parentColumn = null;
            if (detailConfig is not null)
            {
                (detailTable, detailColumns) = ResolveTable(detailConfig.Entity);
                parentColumn = FindColumn(detailColumns, detailConfig.ParentField ?? "mstId")
                    ?? throw Oops.Oh($"子表 {detailConfig.Entity} 上找不到字段 {detailConfig.ParentField}");
            }

            // 只对「自己这张表真有这一列」的条件生效，避免配置换了实体之后 SQL 报列不存在。
            // 注意：过滤器里的键既可能是属性名（mstId）也可能是库里的列名（mstid），必须换成
            // 数据库里的真实列名——PostgreSQL 对带引号的 "mstId" 是大小写敏感的，直接拼会报列不存在。
            //
            // 条件到底筛主表还是子表，由界面传上来的 scope（右侧网格当前实体名）决定：
            // 数据字典的主表是字典类型、子表是字典项，两张表都有 code/name，只按列名猜会把
            // 「字典项关键字」错套到「类型」上，导出文件和界面看到的完全不是一回事。
            // 没带 scope 的老调用方退回原来的启发式：看这一列在不在主表导入配置的字段里。
            var scopeIsDetail = detailConfig is not null
                && !string.IsNullOrWhiteSpace(request?.Scope)
                && string.Equals(request!.Scope, detailConfig.Entity, StringComparison.OrdinalIgnoreCase);
            var scopeIsMaster = !string.IsNullOrWhiteSpace(request?.Scope)
                && string.Equals(request!.Scope, config.Entity, StringComparison.OrdinalIgnoreCase);

            var masterFieldColumns = fields
                .Select(x => string.IsNullOrWhiteSpace(x.Column) ? null : FindColumn(masterColumns, x.Column!))
                .Where(x => x is not null)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<ExportFilter> onDetail = detailConfig is null ? [] : ToColumnFilters(conditions, detailColumns);
            var onMaster = ToColumnFilters(conditions, masterColumns);

            List<ExportFilter> masterFilters;
            List<ExportFilter> detailFilters;
            // 「只拿来把主表限定成有命中明细的那几条」的条件（明细关键字、左右结构选中的类型 id）
            List<ExportFilter> bridgeFilters;

            if (scopeIsDetail)
            {
                // 界面列的是明细（字典项）：所有条件都筛明细，主表只保留“有命中明细”的那几条
                masterFilters = [];
                detailFilters = onDetail;
                bridgeFilters = detailFilters;
            }
            else
            {
                masterFilters = scopeIsMaster
                    ? onMaster
                    : [.. onMaster.Where(x => masterFieldColumns.Contains(x.Column))];
                detailFilters = onDetail;
                bridgeFilters = detailConfig is null || scopeIsMaster
                    ? []
                    : [.. detailFilters.Where(x => !masterFieldColumns.Contains(x.Column))];

                if (!scopeIsMaster && detailConfig is not null)
                {
                    // 既不在主表配置里、子表也没有的键（比如配别的实体时带的 organizationId）：主表有列就按主表筛
                    masterFilters = [.. masterFilters, .. onMaster
                        .Where(x => !masterFieldColumns.Contains(x.Column) && !detailColumns.ContainsKey(x.Key))];
                }
            }

            var masterParameters = new List<SugarParameter>();
            var masterWhere = BuildWhere($"{Quote("isdeleted")} = {BoolLiteral(false)}", masterFilters, masterParameters, "mf");

            if (bridgeFilters.Count > 0)
            {
                // 子查询不用再加租户范围：命中的主表行本身已经按租户筛过，其它租户的明细不可能挂在它的 id 下
                var subParameters = new List<SugarParameter>();
                var subWhere = BuildWhere($"{Quote("isdeleted")} = {BoolLiteral(false)}", bridgeFilters, subParameters, "sf");
                masterWhere += $" AND {Quote("id")} IN (SELECT {Quote(parentColumn!)} FROM {Quote(detailTable)} WHERE {subWhere})";
                masterParameters.AddRange(subParameters);
            }

            masterWhere += TenantScopeSql(masterParameters);

            // 排序跟着界面走：用户点了表头排序，导出的顺序要和他看到的一致。
            // scope 是明细时用户点的列在明细表上，主表仍然按创建时间倒序。
            var masterOrder = $"{Quote("createdtime")} DESC";
            var sortField = string.IsNullOrWhiteSpace(request?.SortField) ? null : request!.SortField!.Trim();
            if (!scopeIsDetail && sortField is not null)
            {
                var sortColumn = FindColumn(masterColumns, sortField)
                    ?? throw Oops.Oh($"导出排序字段 {sortField} 在 {config.Entity} 上不存在。");
                masterOrder = $"{Quote(sortColumn)} {(request!.SortDesc == true ? "DESC" : "ASC")}";
            }

            // 多取一行用来判断是否超限：以前是静默截断 5000 行，用户根本不知道文件不全
            var masterData = Db.Ado.GetDataTable(
                $"SELECT {SelectTopPrefix(maxRows + 1)}* FROM {Quote(masterTable)} WHERE {masterWhere} ORDER BY {masterOrder}{LimitClause(maxRows + 1)}",
                masterParameters);
            if (masterData.Rows.Count > maxRows)
            {
                throw Oops.Oh($"导出数据超过 {maxRows} 行，请先在界面上筛选（例如左侧选一本字典）后再导出。");
            }

            var masterRows = new List<Dictionary<string, object>>();
            var masterIds = new List<object>();
            foreach (DataRow row in masterData.Rows)
            {
                masterRows.Add(RowFromData(masterColumns, row, fields, null));
                masterIds.Add(row["id"]);
            }

            // 一行数据都没有时 MiniExcel 写出的是 <sheetData></sheetData> 的空表：
            // 打开文件既没有表头也没有任何列，用户以为「导出坏了」。这里补一行只有表头的空行，
            // 导出文件至少带着列名（与「下载导入模板」同一做法）。
            if (masterRows.Count == 0)
            {
                masterRows.Add(HeaderRow(fields, null));
            }

            var sheets = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                [config.SheetName] = masterRows
            };

            if (detailConfig is not null && masterIds.Count > 0)
            {
                var idList = string.Join(",", masterIds.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));
                var detailParameters = new List<SugarParameter>();
                var detailWhere = $"{Quote("isdeleted")} = {BoolLiteral(false)} AND {Quote(parentColumn!)} IN ({idList})";
                detailWhere = BuildWhere(detailWhere, detailFilters, detailParameters, "df");
                detailWhere += TenantScopeSql(detailParameters);

                // 明细也要有确定顺序：以前没有 ORDER BY，同一个类型下的字典项在文件里可能乱序
                var detailOrder = $"{Quote(parentColumn!)} ASC, {Quote("createdtime")} ASC";
                if (scopeIsDetail && sortField is not null)
                {
                    var detailSortColumn = FindColumn(detailColumns, sortField)
                        ?? throw Oops.Oh($"导出排序字段 {sortField} 在 {detailConfig!.Entity} 上不存在。");
                    detailOrder = $"{Quote(detailSortColumn)} {(request!.SortDesc == true ? "DESC" : "ASC")}, {Quote(parentColumn!)} ASC";
                }

                var detailData = Db.Ado.GetDataTable($"SELECT * FROM {Quote(detailTable)} WHERE {detailWhere} ORDER BY {detailOrder}", detailParameters);
                var detailRows = new List<Dictionary<string, object>>();
                var idToKey = BuildMasterKeyMap(masterData, masterColumns, config);
                foreach (DataRow row in detailData.Rows)
                {
                    var parentValue = idToKey.TryGetValue(Convert.ToString(row[parentColumn!], CultureInfo.InvariantCulture) ?? string.Empty, out var key) ? key : string.Empty;
                    detailRows.Add(RowFromData(detailColumns, row, detailFields, detailConfig.ParentKeyTitle, parentValue));
                }

                // 主表有数据但明细一条都没命中时，子表 sheet 也要留表头（否则文件里只剩主表一张表）
                if (detailRows.Count == 0)
                {
                    detailRows.Add(HeaderRow(detailFields, detailConfig.ParentKeyTitle));
                }

                sheets[detailConfig.SheetName] = detailRows;
            }
            else if (detailConfig is not null)
            {
                // 主表一行都没有：子表仍要给出「只有表头」的 sheet，配置了主子表就导两张表
                sheets[detailConfig.SheetName] = new List<Dictionary<string, object>> { HeaderRow(detailFields, detailConfig.ParentKeyTitle) };
            }

            using var stream = new MemoryStream();
            await MiniExcel.SaveAsAsync(stream, sheets, excelType: ExcelType.XLSX, printHeader: true);

            // 导出的数据里枚举列写的是中文名，同样带上下拉框：用户改完直接导回，不会拼错名称
            var dropdowns = new List<DropdownSheet> { BuildDropdownSheet(config.SheetName, fields, null, Math.Max(masterRows.Count, 0) + 200) };
            if (detailConfig is not null)
            {
                dropdowns.Add(BuildDropdownSheet(detailConfig.SheetName, detailFields, detailConfig.ParentKeyTitle));
            }

            var bytes = ApplyExportStyle(AddOptionDropdowns(stream.ToArray(), dropdowns));
            return new FileContentResult(bytes, ExcelContentType) { FileDownloadName = $"{FileBaseName(request?.Title, config)}-{DateTime.Now:yyyyMMddHHmmss}.xlsx" };
        }

        /// <summary>
        /// 导入（multipart/form-data）：全量校验通过才落库，任何错误整批回滚
        /// </summary>
        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<ImportResult> Import([Required] IFormFile file, [FromForm] ImportConfigRequest? request = null)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Oh("请选择要导入的 Excel 文件");
            }

            var (config, fields, detailConfig, detailFields) = await LoadConfigAsync(request?.Code);
            var result = new ImportResult();

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            stream.Position = 0;

            var masterHeaders = fields.Select(x => x.Title).ToList();
            var masterTableInfo = ResolveTable(config.Entity);
            var masterRows = ReadRows(stream, config.SheetName, masterHeaders, 0, result.Errors);
            result.MasterRows = masterRows.Count;

            List<Dictionary<string, object?>> detailRows = [];
            var detailTableInfo = (Table: string.Empty, Columns: new Dictionary<string, DbColumnInfo>(StringComparer.OrdinalIgnoreCase));
            Dictionary<string, decimal> parentKeys = new(StringComparer.OrdinalIgnoreCase);
            if (detailConfig is not null)
            {
                var detailHeaders = new List<string>();
                if (!string.IsNullOrWhiteSpace(detailConfig.ParentKeyTitle))
                {
                    detailHeaders.Add(detailConfig.ParentKeyTitle!);
                }

                detailHeaders.AddRange(detailFields.Select(x => x.Title));
                detailTableInfo = ResolveTable(detailConfig.Entity);
                stream.Position = 0;
                detailRows = ReadRows(stream, detailConfig.SheetName, detailHeaders, 0, result.Errors);
                result.DetailRows = detailRows.Count;
            }

            if (result.Errors.Count > 0)
            {
                return result;
            }

            Db.Ado.BeginTran();
            try
            {
                var matchColumn = FindColumn(masterTableInfo.Columns, config.MatchField ?? "code")
                    ?? throw Oops.Oh($"实体 {config.Entity} 上没有判重字段 {config.MatchField}");

                // 导入出来的用户还需要在 SYS_TENANT_USER 落一行，否则登录会报“无权限访问租户”
                var touchedUserIds = new List<decimal>();

                foreach (var (row, index) in masterRows.Select((row, index) => (row, index)))
                {
                    var rowNo = index + 2;
                    var rowValues = ConvertRow(config.Entity, masterTableInfo.Columns, fields, row, rowNo, result.Errors);
                    if (result.Errors.Count > 0)
                    {
                        break;
                    }

                    var matchValue = rowValues.TryGetValue(matchColumn, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
                    if (string.IsNullOrWhiteSpace(matchValue))
                    {
                        result.Errors.Add($"第 {rowNo} 行：判重字段「{config.MatchField}」不能为空");
                        break;
                    }

                    var existedId = FindIdByColumn(masterTableInfo.Table, matchColumn, matchValue!);
                    if (existedId is not null)
                    {
                        if (!config.AllowUpdate)
                        {
                            result.Skipped++;
                        }
                        else
                        {
                            UpdateRow(masterTableInfo.Table, flowedColumns(masterTableInfo.Columns, rowValues), existedId.Value);
                            result.Updated++;
                        }

                        parentKeys[matchValue!] = existedId.Value;
                        touchedUserIds.Add(existedId.Value);
                        continue;
                    }

                    var newId = YitIdHelper.NextId();
                    InsertRow(masterTableInfo.Table, masterTableInfo.Columns, flowedColumns(masterTableInfo.Columns, rowValues), newId);
                    parentKeys[matchValue!] = newId;
                    touchedUserIds.Add(newId);
                    result.Inserted++;
                }

                if (result.Errors.Count == 0 && touchedUserIds.Count > 0 && ResolveEntityType(config.Entity) == typeof(SysUser))
                {
                    await EnsureTenantUserLinksAsync(touchedUserIds);
                }

                if (result.Errors.Count == 0 && detailConfig is not null && detailRows.Count > 0)
                {
                    var parentColumn = FindColumn(detailTableInfo.Columns, detailConfig.ParentField ?? "mstId")
                        ?? throw Oops.Oh($"子表 {detailConfig.Entity} 上找不到字段 {detailConfig.ParentField}");
                    // 子表判重字段：同一父键下判重值相同就是同一行明细。
                    // 以前子表只 Insert，重复导入同一份文件会插出一堆一模一样的字典项（界面看起来就是“更新没生效”）。
                    var detailMatchColumn = FindColumn(detailTableInfo.Columns, detailConfig.MatchField ?? "code")
                        ?? throw Oops.Oh($"实体 {detailConfig.Entity} 上没有判重字段 {detailConfig.MatchField}");
                    var parentTitle = detailConfig.ParentKeyTitle;

                    foreach (var (row, index) in detailRows.Select((row, index) => (row, index)))
                    {
                        var rowNo = index + 2;
                        if (string.IsNullOrWhiteSpace(parentTitle)
                            || !row.TryGetValue(parentTitle!, out var parentKeyRaw)
                            || string.IsNullOrWhiteSpace(Convert.ToString(parentKeyRaw, CultureInfo.InvariantCulture)))
                        {
                            result.Errors.Add($"子表第 {rowNo} 行：缺少主表关联列「{parentTitle}」的值");
                            break;
                        }

                        var parentKey = Convert.ToString(parentKeyRaw, CultureInfo.InvariantCulture)!.Trim();
                        if (!parentKeys.TryGetValue(parentKey, out var parentId))
                        {
                            // 文件里没写主表那一行（用户只想改几个字典项时常见）时，回库里按主表的判重字段找一次：
                            // 以前这种情况直接报“找不到主表记录”，导致「只导字典项」永远失败。
                            var masterMatchColumn = FindColumn(masterTableInfo.Columns, detailConfig.ParentMatchField ?? config.MatchField ?? "code");
                            if (masterMatchColumn is not null)
                            {
                                var existedParentId = FindIdByColumn(masterTableInfo.Table, masterMatchColumn, parentKey);
                                if (existedParentId is not null)
                                {
                                    parentKeys[parentKey] = existedParentId.Value;
                                }
                            }
                        }

                        if (!parentKeys.TryGetValue(parentKey, out parentId))
                        {
                            result.Errors.Add($"子表第 {rowNo} 行：找不到主表记录（{parentTitle} = {parentKey}），请先导入或手工新增主表数据");
                            break;
                        }

                        var rowValues = ConvertRow(detailConfig.Entity, detailTableInfo.Columns, detailFields, row, rowNo, result.Errors);
                        if (result.Errors.Count > 0)
                        {
                            break;
                        }

                        var detailMatchValue = rowValues.TryGetValue(detailMatchColumn, out var detailMatchRaw)
                            ? Convert.ToString(detailMatchRaw, CultureInfo.InvariantCulture)
                            : null;
                        if (string.IsNullOrWhiteSpace(detailMatchValue))
                        {
                            result.Errors.Add($"子表第 {rowNo} 行：判重字段「{detailConfig.MatchField}」不能为空");
                            break;
                        }

                        rowValues[parentColumn] = parentId;

                        // 判重范围限定在同一个父键下：字典项编码只在一本字典里唯一
                        var existedDetailId = FindIdByColumn(detailTableInfo.Table, detailMatchColumn, detailMatchValue!, parentColumn, parentId);
                        if (existedDetailId is not null)
                        {
                            if (!detailConfig.AllowUpdate)
                            {
                                result.Skipped++;
                            }
                            else
                            {
                                UpdateRow(detailTableInfo.Table, flowedColumns(detailTableInfo.Columns, rowValues), existedDetailId.Value);
                                result.Updated++;
                            }

                            continue;
                        }

                        InsertRow(detailTableInfo.Table, detailTableInfo.Columns, flowedColumns(detailTableInfo.Columns, rowValues), YitIdHelper.NextId());
                        result.Inserted++;
                    }
                }

                if (result.Errors.Count > 0)
                {
                    Db.Ado.RollbackTran();
                }
                else
                {
                    Db.Ado.CommitTran();
                }
            }
            catch
            {
                Db.Ado.RollbackTran();
                throw;
            }

            return result;

            // 只把“实体上真实存在且本次给了值”的列交出去
            static Dictionary<string, object?> flowedColumns(Dictionary<string, DbColumnInfo> columns, Dictionary<string, object?> values)
                => values.Where(x => columns.ContainsKey(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        }

        // 下载类动作一律只保留 POST（框架约定：所有动作都支持 POST，控制器里不允许出现 GET 动作，
        // BaseCore.SelfTest 会检查）。浏览器侧不直接访问 /api/**（只认 Bearer 令牌、不认 Cookie），
        // 而是走界面的 /admin/api/transfer/* 代理端点：由 UiApiClient 带会话令牌 POST 到这里取回字节。

    }
}