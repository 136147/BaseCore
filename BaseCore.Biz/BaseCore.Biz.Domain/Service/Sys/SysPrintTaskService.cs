using Furion.FriendlyException;
using System.Text.Json;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 打印任务服务（SYS_PRINT_TASK）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 外部系统调 <c>POST /api/PrintJob/Invoke</c> 传「模板编码 + 打印参数」；任务落在本表状态 0（待打印）。
    /// 打印服务页面（BaseCore.PrintHost 的 /print）定时轮询，用带 <c>Status = 0</c> 条件的 UPDATE
    /// 抢占成 1（已认领），抢到才弹预览窗口——多标签页 / 多实例不会重复弹同一张单。
    /// </para>
    /// <para>
    /// 打印动作本身在浏览器里做（预览窗口点「打印」走 <c>window.print()</c>），
    /// 完成后页面回执 <see cref="CompleteAsync"/>：成功 → 2，失败 → 4，用户取消 → 3。
    /// </para>
    /// </remarks>
    public interface ISysPrintTaskService
    {
        /// <summary>外部调用投递打印任务（同租户 + 同 TaskNo 幂等）</summary>
        Task<PrintInvokeResult> InvokeAsync(PrintInvokeRequest data);

        /// <summary>外部调用批量投递：多个模板 × 每个模板多组数据，一个数据组落一条任务（同租户 + 同 TaskNo 幂等）</summary>
        Task<PrintInvokeBatchResult> InvokeBatchAsync(PrintInvokeBatchRequest data);

        /// <summary>分页数据（后台/打印服务页面的历史列表）</summary>
        Task<PagedRes<SysPrintTaskOutDto>> GetPageListAsync(SysPrintTaskSearchDto data);

        /// <summary>待打印任务（状态 0，最多 <paramref name="take"/> 条，先进先出）</summary>
        Task<List<SysPrintTaskOutDto>> GetPendingAsync(int take = 20);

        /// <summary>认领（0 → 1）；被别的标签页抢先时返回 null</summary>
        Task<SysPrintTaskOutDto?> ClaimAsync(decimal id);

        /// <summary>回执打印结果（1 → 2 或 4）</summary>
        Task<bool> CompleteAsync(PrintTaskCompleteRequest data);

        /// <summary>取消（0/1 → 3）</summary>
        Task<bool> CancelAsync(decimal id);
    }

    /// <inheritdoc />
    public class SysPrintTaskService(ISqlSugarClient Db, ISysPrintLogService SysPrintLogService) : ISysPrintTaskService, ITransient
    {
        /// <inheritdoc />
        public async Task<PrintInvokeResult> InvokeAsync(PrintInvokeRequest data)
        {
            if (data is null || string.IsNullOrWhiteSpace(data.TemplateCode))
            {
                throw Oops.Oh("缺少模板编码（TemplateCode）！");
            }

            var code = data.TemplateCode.Trim();
            var template = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => x.Code == code)
                .FirstAsync()
                ?? throw Oops.Oh($"打印模板 {code} 不存在或已被删除！");

            if (!template.IsEnabled)
            {
                throw Oops.Oh($"打印模板 {code} 已停用，不能打印！");
            }

            var copies = data.Copies <= 0 ? 1 : data.Copies > 99 ? 99 : data.Copies;
            var taskNo = string.IsNullOrWhiteSpace(data.TaskNo) ? null : data.TaskNo.Trim();
            var tenantId = HttpContextHelper.TenantId;

            // 幂等：调用方自带编号时，同一编号只生成一条任务（重试/超时重发不会打出两张单）
            if (!string.IsNullOrEmpty(taskNo))
            {
                var exists = await Db.Queryable<SysPrintTask>()
                    .NotDel()
                    .Where(x => x.TaskNo == taskNo && x.TenantId == tenantId)
                    .FirstAsync();

                if (exists is not null)
                {
                    return new PrintInvokeResult
                    {
                        TaskId = exists.Id,
                        TaskNo = exists.TaskNo,
                        TemplateCode = exists.TemplateCode,
                        TemplateTitle = exists.TemplateTitle,
                        Status = exists.Status,
                        Duplicated = true
                    };
                }
            }

            var now = DateTime.Now;
            var task = new SysPrintTask
            {
                Id = YitIdHelper.NextId(),
                TaskNo = taskNo ?? $"PT{now:yyyyMMddHHmmss}{Random.Shared.Next(1000, 9999)}",
                TemplateId = template.Id,
                TemplateCode = template.Code,
                TemplateTitle = string.IsNullOrWhiteSpace(template.Title) ? template.Name : template.Title,
                Params = NormalizeInvokeParams(data.Params),
                Copies = copies,
                Status = SysPrintTaskStatus.Pending,
                Source = data.Source?.Trim(),
                RequestIp = HttpContextHelper.RequestIpv4 ?? string.Empty,
                IsDeleted = false,
                IsEnabled = true,
                TenantId = tenantId,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = now,
                UpdatedTime = now
            };

            await Db.Insertable(task).ExecuteCommandAsync();

            // 记日志失败不能影响打印主流程（打印任务已经生成，日志只是复盘材料）
            await SysPrintLogService.WriteSilentAsync(SysPrintLogAction.Invoke, task.TemplateCode, task.TemplateTitle,
                task.TaskNo, task.Copies, task.Params, true, "生成打印任务", task.Source ?? "api");

            return new PrintInvokeResult
            {
                TaskId = task.Id,
                TaskNo = task.TaskNo,
                TemplateCode = task.TemplateCode,
                TemplateTitle = task.TemplateTitle,
                Status = task.Status,
                Duplicated = false
            };
        }

        /// <inheritdoc />
        public async Task<PrintInvokeBatchResult> InvokeBatchAsync(PrintInvokeBatchRequest data)
        {
            if (data is null || data.Templates is null || data.Templates.Count == 0)
            {
                throw Oops.Oh("批量打印至少要传一个模板（Templates）！");
            }

            // 批次号会拼进任务编号（varchar(40)），留出 "-0001" 的位数
            var batchNo = string.IsNullOrWhiteSpace(data.BatchNo) ? null : data.BatchNo.Trim();
            if (batchNo is { Length: > 32 })
            {
                batchNo = batchNo[..32];
            }

            // 先把「模板 × 数据组」展开成待投递列表，再逐条走 InvokeAsync：
            // 校验、幂等、落库、审计日志都只有一份实现（批量不该有第二套规则）
            var planned = new List<(string TemplateCode, JsonElement? Params, int? Copies)>();
            foreach (var template in data.Templates)
            {
                if (template is null || string.IsNullOrWhiteSpace(template.TemplateCode))
                {
                    throw Oops.Oh("批量打印的每个模板都要有模板编码（TemplateCode）！");
                }

                if (template.DataSets is { Count: > 0 })
                {
                    foreach (var dataSet in template.DataSets)
                    {
                        planned.Add((template.TemplateCode.Trim(), dataSet, template.Copies));
                    }
                }
                else
                {
                    planned.Add((template.TemplateCode.Trim(), template.Params, template.Copies));
                }
            }

            if (planned.Count == 0)
            {
                throw Oops.Oh("批量打印没有可投递的数据组！");
            }

            var result = new PrintInvokeBatchResult
            {
                BatchNo = batchNo,
                Total = planned.Count
            };

            for (var index = 0; index < planned.Count; index++)
            {
                var item = planned[index];
                var one = await InvokeAsync(new PrintInvokeRequest
                {
                    TemplateCode = item.TemplateCode,
                    Params = item.Params,
                    Copies = item.Copies ?? data.Copies,
                    Source = data.Source,
                    // 有批次号才给任务编号：外部重发同一批次号时按编号幂等，不会重复出纸
                    TaskNo = batchNo is null ? null : $"{batchNo}-{index + 1:0000}"
                });

                if (one.Duplicated)
                {
                    result.Duplicated++;
                }
                else
                {
                    result.Created++;
                }

                result.Tasks.Add(one);
            }

            return result;
        }

        /// <inheritdoc />
        public async Task<PagedRes<SysPrintTaskOutDto>> GetPageListAsync(SysPrintTaskSearchDto data)
        {
            data ??= new SysPrintTaskSearchDto();
            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = data.PageSize is <= 0 or > 200 ? 15 : data.PageSize;
            var templateCode = data.TemplateCode?.Trim();
            var keyword = data.Keyword?.Trim();
            var hasStatus = data.Status.HasValue;
            var statusValue = data.Status ?? -1;

            RefAsync<int> total = 0;
            var rows = await BuildPageQuery(templateCode, keyword, hasStatus, statusValue)
                .OrderByDescending(x => x.CreatedTime)
                .Select(x => new SysPrintTaskOutDto
                {
                    Id = x.Id,
                    TaskNo = x.TaskNo,
                    TemplateId = x.TemplateId,
                    TemplateCode = x.TemplateCode,
                    TemplateTitle = x.TemplateTitle,
                    Params = x.Params,
                    Copies = x.Copies,
                    Status = x.Status,
                    Source = x.Source,
                    RequestIp = x.RequestIp,
                    ClaimedBy = x.ClaimedBy,
                    ClaimedTime = x.ClaimedTime,
                    PrintedTime = x.PrintedTime,
                    Message = x.Message,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            foreach (var row in rows)
            {
                row.StatusText = SysPrintTaskStatus.Text(row.Status);
            }

            return new PagedRes<SysPrintTaskOutDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }

        /// <inheritdoc />
        public async Task<List<SysPrintTaskOutDto>> GetPendingAsync(int take = 20)
        {
            var limit = take is <= 0 or > 100 ? 20 : take;
            var rows = await Db.Queryable<SysPrintTask>()
                .NotDel()
                .Where(x => x.Status == SysPrintTaskStatus.Pending)
                .OrderBy(x => x.CreatedTime)
                .Take(limit)
                .Select(x => new SysPrintTaskOutDto
                {
                    Id = x.Id,
                    TaskNo = x.TaskNo,
                    TemplateId = x.TemplateId,
                    TemplateCode = x.TemplateCode,
                    TemplateTitle = x.TemplateTitle,
                    Params = x.Params,
                    Copies = x.Copies,
                    Status = x.Status,
                    Source = x.Source,
                    CreatedTime = x.CreatedTime
                })
                .ToListAsync();

            foreach (var row in rows)
            {
                row.StatusText = SysPrintTaskStatus.Text(row.Status);
            }

            return rows;
        }

        /// <inheritdoc />
        public async Task<SysPrintTaskOutDto?> ClaimAsync(decimal id)
        {
            if (id <= 0)
            {
                return null;
            }

            var now = DateTime.Now;
            var userName = HttpContextHelper.UserId.ToString();

            // 带 Status = 0 条件抢占：影响行数为 0 说明已经被别的标签页/实例认领了
            var affected = await Db.Updateable<SysPrintTask>()
                .SetColumns(x => x.Status == SysPrintTaskStatus.Claimed)
                .SetColumns(x => x.ClaimedBy == userName)
                .SetColumns(x => x.ClaimedTime == now)
                .SetColumns(x => x.UpdatedTime == now)
                .Where(x => x.Id == id && x.Status == SysPrintTaskStatus.Pending && !x.IsDeleted)
                .ExecuteCommandAsync();

            if (affected <= 0)
            {
                return null;
            }

            var entity = await Db.Queryable<SysPrintTask>().NotDel().Where(x => x.Id == id).FirstAsync();
            if (entity is null)
            {
                return null;
            }

            await SysPrintLogService.WriteSilentAsync(SysPrintLogAction.Claim, entity.TemplateCode, entity.TemplateTitle,
                entity.TaskNo, entity.Copies, entity.Params, true, "打印终端认领任务", "web");

            return new SysPrintTaskOutDto
            {
                Id = entity.Id,
                TaskNo = entity.TaskNo,
                TemplateId = entity.TemplateId,
                TemplateCode = entity.TemplateCode,
                TemplateTitle = entity.TemplateTitle,
                Params = entity.Params,
                Copies = entity.Copies,
                Status = entity.Status,
                StatusText = SysPrintTaskStatus.Text(entity.Status),
                Source = entity.Source,
                ClaimedBy = entity.ClaimedBy,
                ClaimedTime = entity.ClaimedTime,
                CreatedTime = entity.CreatedTime
            };
        }

        /// <inheritdoc />
        public async Task<bool> CompleteAsync(PrintTaskCompleteRequest data)
        {
            if (data is null || data.Id <= 0)
            {
                throw Oops.Oh("缺少要回执的打印任务主键！");
            }

            var now = DateTime.Now;
            var status = data.Success ? SysPrintTaskStatus.Printed : SysPrintTaskStatus.Failed;
            var message = Truncate(data.Message, 500);

            var affected = await Db.Updateable<SysPrintTask>()
                .SetColumns(x => x.Status == status)
                .SetColumns(x => x.PrintedTime == now)
                .SetColumns(x => x.Message == message)
                .SetColumns(x => x.UpdatedTime == now)
                .Where(x => x.Id == data.Id && !x.IsDeleted)
                .ExecuteCommandAsync();

            if (affected > 0)
            {
                // 回执里只有主键，模板信息回查一次：日志要能独立读，不能只有一串 Id
                var task = await Db.Queryable<SysPrintTask>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
                if (task is not null)
                {
                    await SysPrintLogService.WriteSilentAsync(
                        data.Success ? SysPrintLogAction.Print : SysPrintLogAction.Fail,
                        task.TemplateCode, task.TemplateTitle, task.TaskNo, task.Copies, task.Params,
                        data.Success, message is null or "" ? (data.Success ? "打印完成" : "打印失败") : message, "web");
                }
            }

            return affected > 0;
        }

        /// <inheritdoc />
        public async Task<bool> CancelAsync(decimal id)
        {
            if (id <= 0)
            {
                return false;
            }

            var now = DateTime.Now;
            var affected = await Db.Updateable<SysPrintTask>()
                .SetColumns(x => x.Status == SysPrintTaskStatus.Canceled)
                .SetColumns(x => x.UpdatedTime == now)
                .Where(x => x.Id == id
                            && !x.IsDeleted
                            && (x.Status == SysPrintTaskStatus.Pending || x.Status == SysPrintTaskStatus.Claimed))
                .ExecuteCommandAsync();

            if (affected > 0)
            {
                var task = await Db.Queryable<SysPrintTask>().NotDel().Where(x => x.Id == id).FirstAsync();
                if (task is not null)
                {
                    await SysPrintLogService.WriteSilentAsync(SysPrintLogAction.Cancel, task.TemplateCode,
                        task.TemplateTitle, task.TaskNo, task.Copies, task.Params, true, "任务已取消", "web");
                }
            }

            return affected > 0;
        }

        /// <summary>统一的分页查询条件（列表页用）</summary>
        private ISugarQueryable<SysPrintTask> BuildPageQuery(string? templateCode, string? keyword, bool hasStatus, int statusValue)
        {
            return Db.Queryable<SysPrintTask>()
                .NotDel()
                .WhereIF(!string.IsNullOrEmpty(templateCode), x => x.TemplateCode == templateCode)
                .WhereIF(hasStatus, x => x.Status == statusValue)
                .WhereIF(!string.IsNullOrEmpty(keyword), x => x.TaskNo!.Contains(keyword!) || x.Source!.Contains(keyword!));
        }

        /// <summary>
        /// 外部调用传进来的打印参数：对象原样序列化，字符串按内层 JSON 解析，其它形态拒绝。
        /// </summary>
        /// <remarks>
        /// 两种写法都要支持：外部系统习惯直接 POST JSON 对象；也有一些网关只会拼字符串。
        /// </remarks>
        private static string? NormalizeInvokeParams(JsonElement? element)
        {
            if (element is null)
            {
                return null;
            }

            var value = element.Value;
            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return null;
                case JsonValueKind.Object:
                    return NormalizeParams(value.GetRawText());
                case JsonValueKind.String:
                    return NormalizeParams(value.GetString());
                default:
                    throw Oops.Oh("打印参数必须是 JSON 对象，例如 {\"orderNo\":\"SO20260101\"}");
            }
        }

        /// <summary>参数必须是 JSON 对象（空值返回 null）</summary>
        private static string? NormalizeParams(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw Oops.Oh("打印参数必须是 JSON 对象，例如 {\"orderNo\":\"SO20260101\"}");
                }
            }
            catch (JsonException)
            {
                throw Oops.Oh("打印参数不是合法的 JSON！");
            }

            return json;
        }

        /// <summary>截断到列宽上限</summary>
        private static string? Truncate(string? text, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            return text.Length <= maxLength ? text : text[..maxLength];
        }
    }
}
