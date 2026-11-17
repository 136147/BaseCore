namespace BaseCore.Biz.Application.Controller
{
    using MiniExcelLibs;
    using BaseCore.Biz.Application.Report;
    using System.Text.Json;

    /// <summary>
    /// 报表服务
    /// </summary>
    /// <remarks>
    /// M1 只提供报表定义 CRUD 与运行入口（发布到菜单、页面与导出在 M2）。
    /// 运行默认按当前租户取数；<c>RunCrossTenant</c> 只有平台管理员、且报表与数据集都开启跨租户时可用。
    /// </remarks>
    [ApiDescriptionSettings("报表服务", Tag = "报表服务", Description = "报表定义与运行")]
    public class SysReportController(
        ISysReportService SysReportService,
        ISysPrintTaskService SysPrintTasks,
        ISysPrintTemplateService SysPrintTemplates)
        : IBaseTController<SysReportSaveDto, SysReportOutDto, SysReportSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysReportService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysReportOutDto> Get(IdRequest request)
        {
            return await SysReportService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysReportOutDto>> List(SysReportSearchDto data)
        {
            return await SysReportService.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysReportSaveDto data)
        {
            return await SysReportService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysReportSaveDto data)
        {
            return await SysReportService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysReportSaveDto> data)
        {
            return await SysReportService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 运行报表（当前租户范围）
        /// </summary>
        /// <param name="request">报表主键 + 参数 + 分页</param>
        [HttpPost]
        public async Task<ReportRunResult> Run(ReportRunRequest request)
        {
            return await SysReportService.RunAsync(request.ReportId ?? 0, request, false);
        }

        /// <summary>
        /// 跨租户运行（仅平台管理员，报表需开启跨租户）
        /// </summary>
        /// <param name="request">报表主键 + 参数 + 租户范围 + 分页</param>
        [HttpPost]
        public async Task<ReportRunResult> RunCrossTenant(ReportRunRequest request)
        {
            return await SysReportService.RunAsync(request.ReportId ?? 0, request, true);
        }

        /// <summary>发布到菜单（Type=Tab 一行：租户写 SYS_MENU、平台写 PLAT_MENU；可指定挂靠的父菜单）</summary>
        [HttpPost]
        public async Task<ReportActionResult> Publish(ReportPublishRequest request)
        {
            var (ok, message) = await SysReportService.PublishAsync(
                request.Id,
                request.ParentMenuId,
                request.MenuName,
                request.Icon);
            return new ReportActionResult { Ok = ok, Message = message };
        }

        /// <summary>发布到菜单时可选的父菜单（目录优先，不含按钮）</summary>
        [HttpPost]
        public async Task<List<ReportMenuTargetDto>> MenuTargets()
        {
            return await SysReportService.MenuTargetsAsync();
        }

        /// <summary>取消发布（软删菜单行并清空 MenuId）</summary>
        [HttpPost]
        public async Task<ReportActionResult> Unpublish(IdRequest request)
        {
            var (ok, message) = await SysReportService.UnpublishAsync(request.Id);
            return new ReportActionResult { Ok = ok, Message = message };
        }

        /// <summary>按编码取报表（发布页入口只有编码）</summary>
        [HttpPost]
        public async Task<SysReportOutDto?> GetByCode(ReportCodeRequest request)
        {
            return await SysReportService.GetByCodeAsync(request.Code);
        }

        /// <summary>按编码运行（发布页入口）</summary>
        [HttpPost]
        public async Task<ReportRunResult> RunByCode(ReportRunRequest request)
        {
            return await SysReportService.RunByCodeAsync(request.Code, request, false);
        }

        /// <summary>按编码跨租户运行（平台发布页）</summary>
        [HttpPost]
        public async Task<ReportRunResult> RunByCodeCrossTenant(ReportRunRequest request)
        {
            return await SysReportService.RunByCodeAsync(request.Code, request, true);
        }

        /// <summary>按编码导出 Excel（MiniExcel；导出全量行，不分页）</summary>
        [HttpPost]
        public async Task<IActionResult> ExportByCode(ReportRunRequest request)
        {
            request.All = true;
            var result = await SysReportService.RunByCodeAsync(request.Code, request, false);
            if (!result.Ok)
            {
                return new BadRequestObjectResult(new { message = result.Message });
            }

            var rows = new List<Dictionary<string, object?>>();
            foreach (var dataRow in result.Rows)
            {
                var row = new Dictionary<string, object?>();
                for (var index = 0; index < result.Columns.Count; index++)
                {
                    var column = result.Columns[index];
                    var key = string.IsNullOrWhiteSpace(column.Label) ? column.Field : column.Label;
                    row[key ?? $"c{index}"] = index < dataRow.Count ? dataRow[index] : null;
                }

                rows.Add(row);
            }

            var stream = new MemoryStream();
            await MiniExcel.SaveAsAsync(stream, rows, excelType: ExcelType.XLSX, printHeader: true);
            stream.Position = 0;

            var name = string.IsNullOrWhiteSpace(request.Code) ? "report" : request.Code!.Trim();
            return new FileStreamResult(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
            {
                FileDownloadName = name + ".xlsx"
            };
        }

        /// <summary>按编码导出 PDF（纯托管生成，纸张/方向取报表配置）</summary>
        [HttpPost]
        public async Task<IActionResult> ExportPdfByCode(ReportRunRequest request)
        {
            request.All = true;
            var report = await SysReportService.GetByCodeAsync(request.Code);
            var result = await SysReportService.RunByCodeAsync(request.Code, request, false);
            if (!result.Ok)
            {
                return new BadRequestObjectResult(new { message = result.Message });
            }

            byte[] bytes;
            try
            {
                bytes = ReportPdfWriter.Build(
                    report?.Name ?? request.Code ?? "报表",
                    result,
                    new ReportPdfOptions
                    {
                        PaperSize = report?.PaperSize,
                        Landscape = string.Equals(report?.Orientation, "Landscape", StringComparison.OrdinalIgnoreCase)
                    });
            }
            catch (Exception exception)
            {
                return new BadRequestObjectResult(new { message = "导出 PDF 失败：" + exception.Message });
            }

            var name = string.IsNullOrWhiteSpace(request.Code) ? "report" : request.Code!.Trim();
            return new FileStreamResult(new MemoryStream(bytes), "application/pdf")
            {
                FileDownloadName = name + ".pdf"
            };
        }

        /// <summary>按编码套用打印模板投递打印任务（打印动作由打印服务页面认领后由人确认）</summary>
        [HttpPost]
        public async Task<ReportActionResult> PrintByCode(ReportPrintRequest request)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Code))
            {
                return new ReportActionResult { Ok = false, Message = "缺少报表编码（Code）。" };
            }

            var report = await SysReportService.GetByCodeAsync(request.Code);
            if (report is null)
            {
                return new ReportActionResult { Ok = false, Message = "报表不存在或已删除。" };
            }

            var templateCode = request.TemplateCode?.Trim();
            if (string.IsNullOrWhiteSpace(templateCode))
            {
                if (report.PrintTemplateId is null or <= 0)
                {
                    return new ReportActionResult { Ok = false, Message = "该报表还没有绑定打印模板：请先到报表编辑里选择模板，或显式传入 TemplateCode。" };
                }

                var template = await SysPrintTemplates.GetByIdAsync(report.PrintTemplateId.Value);
                templateCode = template?.Code?.Trim();
                if (string.IsNullOrWhiteSpace(templateCode))
                {
                    return new ReportActionResult { Ok = false, Message = "报表绑定的打印模板不存在或已删除。" };
                }
            }

            var runRequest = new ReportRunRequest
            {
                Code = request.Code,
                Params = request.Params ?? [],
                All = true,
                TenantIds = request.TenantIds,
                // 打印/导出要和屏幕上看到的一致：把运行页上的列筛选与排序一并带上
                Filters = request.Filters ?? [],
                OrderBy = request.OrderBy,
                Descending = request.Descending
            };

            ReportRunResult run;
            try
            {
                run = await SysReportService.RunByCodeAsync(request.Code, runRequest, request.TenantIds is { Count: > 0 });
            }
            catch (Exception exception)
            {
                return new ReportActionResult { Ok = false, Message = "查询报表失败：" + exception.Message };
            }

            if (!run.Ok)
            {
                return new ReportActionResult { Ok = false, Message = run.Message };
            }

            try
            {
                var task = await SysPrintTasks.InvokeAsync(new PrintInvokeRequest
                {
                    TemplateCode = templateCode!,
                    Copies = request.Copies is <= 0 or > 99 ? 1 : request.Copies,
                    Params = JsonSerializer.SerializeToElement(BuildPrintPayload(report, run)),
                    Source = "report:" + (report.Code ?? request.Code)
                });

                return new ReportActionResult
                {
                    Ok = true,
                    Message = $"已投递打印任务 {task.TaskNo}（模板 {task.TemplateCode}）：到打印服务页面认领后打印。"
                };
            }
            catch (Exception exception)
            {
                return new ReportActionResult { Ok = false, Message = "投递打印任务失败：" + exception.Message };
            }
        }

        /// <summary>
        /// 把执行结果装成打印模板的数据：<c>items</c>/<c>rows</c> 是数据行（table 元素的 source），
        /// 其余是标题、时间、总行数这类标量参数。
        /// </summary>
        private static Dictionary<string, object?> BuildPrintPayload(SysReportOutDto report, ReportRunResult result)
        {
            var items = new List<Dictionary<string, object?>>(result.Rows.Count);
            for (var index = 0; index < result.Rows.Count; index++)
            {
                var dataRow = result.Rows[index];
                var item = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var c = 0; c < result.Columns.Count; c++)
                {
                    var column = result.Columns[c];
                    var key = string.IsNullOrWhiteSpace(column.Field)
                        ? (string.IsNullOrWhiteSpace(column.Label) ? $"c{c}" : column.Label!)
                        : column.Field!;
                    if (item.ContainsKey(key))
                    {
                        key += "_" + c;
                    }

                    item[key] = c < dataRow.Count ? NormalizePrintValue(dataRow[c]) : null;
                }

                items.Add(item);
            }

            return new Dictionary<string, object?>
            {
                ["reportName"] = report.Name,
                ["reportCode"] = report.Code,
                ["category"] = report.Category,
                ["generatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["total"] = result.Total,
                ["rowCount"] = items.Count,
                ["items"] = items,
                ["rows"] = items
            };
        }

        private static object? NormalizePrintValue(object? value)
        {
            return value switch
            {
                null => null,
                DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss"),
                DateOnly date => date.ToString("yyyy-MM-dd"),
                bool flag => flag ? "是" : "否",
                _ => value
            };
        }
    }
}
