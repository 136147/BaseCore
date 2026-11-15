using System;
using System.Threading.Tasks;
using BaseCore.DBCore.Domain;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 打印日志服务（SYS_PRINT_LOG）
    /// </summary>
    /// <remarks>
    /// 写入一定要「安静」：打印日志是旁路，写不进去不能把打印本身搞失败
    /// （外部系统辛辛苦苦调一次接口，不该因为我们记日志失败而拿不到任务号）。
    /// 所以对外同时提供 <see cref="WriteAsync"/>（返回 bool）与内部静默写法。
    /// </remarks>
    public interface ISysPrintLogService
    {
        /// <summary>分页查询（界面「打印日志」用）</summary>
        Task<PagedRes<SysPrintLogOutDto>> GetPageListAsync(SysPrintLogSearchDto search);

        /// <summary>写一条日志；失败返回 false（不抛异常）</summary>
        Task<bool> WriteAsync(PrintLogWriteRequest request, string? source = null);

        /// <summary>内部调用：按动作写一条日志，失败静默</summary>
        Task WriteSilentAsync(string? action, string? templateCode, string? templateTitle, string? taskNo,
            int copies, string? paramsJson, bool success, string? message, string? source);
    }

    /// <inheritdoc />
    public class SysPrintLogService(ISqlSugarClient Db) : ISysPrintLogService, ITransient
    {
        /// <inheritdoc />
        public async Task<PagedRes<SysPrintLogOutDto>> GetPageListAsync(SysPrintLogSearchDto search)
        {
            search ??= new SysPrintLogSearchDto();

            var keyword = search.Keyword?.Trim();
            var hasKeyword = !string.IsNullOrWhiteSpace(keyword);
            var hasTemplateCode = !string.IsNullOrWhiteSpace(search.TemplateCode);
            var hasAction = !string.IsNullOrWhiteSpace(search.Action);
            var templateCode = search.TemplateCode?.Trim();
            var action = search.Action?.Trim();

            RefAsync<int> total = 0;
            var rows = await Db.Queryable<SysPrintLog>()
                .Where(x => !x.IsDeleted)
                .WhereIF(hasTemplateCode, x => x.TemplateCode == templateCode)
                .WhereIF(hasAction, x => x.Action == action)
                .WhereIF(hasKeyword, x => x.TaskNo!.Contains(keyword!)
                    || x.TemplateCode!.Contains(keyword!)
                    || x.TemplateTitle!.Contains(keyword!)
                    || x.UserName!.Contains(keyword!))
                // 后台网格的列筛选/表头排序由 BaseSearch 的 QueryParams/OrderParams 驱动，
                // 不接这一层的话「列设置 → 筛选」在打印日志页点不动。
                .Where(search)
                .Select(x => new SysPrintLogOutDto
                {
                    Id = x.Id,
                    TaskNo = x.TaskNo,
                    TemplateId = x.TemplateId,
                    TemplateCode = x.TemplateCode,
                    TemplateTitle = x.TemplateTitle,
                    Action = x.Action,
                    Copies = x.Copies,
                    Params = x.Params,
                    Source = x.Source,
                    ClientIp = x.ClientIp,
                    UserId = x.UserId,
                    UserName = x.UserName,
                    Success = x.Success,
                    Message = x.Message,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime
                })
                .ToPageListAsync(search.PageIndex, search.PageSize, total);

            return new PagedRes<SysPrintLogOutDto>
            {
                PageIndex = search.PageIndex,
                PageSize = search.PageSize,
                TotalCount = total.Value,
                Datas = rows
            };
        }

        /// <inheritdoc />
        public async Task<bool> WriteAsync(PrintLogWriteRequest request, string? source = null)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Action))
            {
                throw Oops.Oh("缺少日志动作（print / preview / cancel / fail）。");
            }

            var code = request.TemplateCode?.Trim();
            var template = string.IsNullOrWhiteSpace(code)
                ? null
                : await Db.Queryable<SysPrintTemplate>()
                    .Where(x => !x.IsDeleted && x.Code == code)
                    .OrderBy(x => x.CreatedTime, OrderByType.Desc)
                    .FirstAsync();

            var paramsJson = NormalizeParams(request.Params);
            var copies = request.Copies <= 0 ? 1 : Math.Min(request.Copies, 999);

            return await WriteCoreAsync(request.Action!.Trim().ToLowerInvariant(), code,
                template?.Title, request.TaskNo?.Trim(), template?.Id, copies, paramsJson,
                request.Success, request.Message, source ?? "web");
        }

        /// <inheritdoc />
        public async Task WriteSilentAsync(string? action, string? templateCode, string? templateTitle, string? taskNo,
            int copies, string? paramsJson, bool success, string? message, string? source)
        {
            try
            {
                await WriteCoreAsync(action, templateCode, templateTitle, taskNo, null, copies, paramsJson,
                    success, message, source ?? "api");
            }
            catch
            {
                // 日志写失败不影响主流程：删掉这句注释就等着「日志表满/字段超长」把打印搞挂
            }
        }

        /// <summary>真正落库：所有写入路径都走这里，保证列取值一致</summary>
        private async Task<bool> WriteCoreAsync(string? action, string? templateCode, string? templateTitle,
            string? taskNo, decimal? templateId, int copies, string? paramsJson, bool success, string? message,
            string? source)
        {
            var userId = HttpContextHelper.UserId;

            var row = new SysPrintLog
            {
                Id = YitIdHelper.NextId(),
                TaskNo = Truncate(taskNo, 40),
                TemplateId = templateId,
                TemplateCode = Truncate(templateCode, 20),
                TemplateTitle = Truncate(templateTitle, 100),
                Action = Truncate(action, 20),
                Copies = copies <= 0 ? 1 : copies,
                Params = paramsJson,
                Source = Truncate(source, 50),
                ClientIp = Truncate(HttpContextHelper.RequestIpv4, 64),
                UserId = userId > 0 ? userId : null,
                UserName = Truncate(await ResolveUserNameAsync(userId), 50),
                Success = success,
                Message = Truncate(message, 500),
                TenantId = HttpContextHelper.TenantId ?? string.Empty,
                IsDeleted = false,
                IsEnabled = true,
                CreatedTime = DateTime.Now
            };

            await Db.Insertable(row).ExecuteCommandAsync();
            return true;
        }

        /// <summary>操作人账号：只多查一次，查不到就算了（接口令牌调用没有登录用户）</summary>
        private async Task<string?> ResolveUserNameAsync(decimal userId)
        {
            if (userId <= 0)
            {
                return null;
            }

            try
            {
                var user = await Db.Queryable<SysUser>()
                    .Where(x => !x.IsDeleted && x.Id == userId)
                    .Select(x => new { x.UserName, x.UserCode })
                    .FirstAsync();

                return string.IsNullOrWhiteSpace(user?.UserName) ? user?.UserCode : user!.UserName;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>参数列只收 JSON 对象原文；对象与对象字符串都接受</summary>
        private static string? NormalizeParams(System.Text.Json.JsonElement? element)
        {
            if (element is null)
            {
                return null;
            }

            var value = element.Value;
            switch (value.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Null:
                case System.Text.Json.JsonValueKind.Undefined:
                    return null;
                case System.Text.Json.JsonValueKind.Object:
                    return value.GetRawText();
                case System.Text.Json.JsonValueKind.String:
                    var raw = value.GetString();
                    return string.IsNullOrWhiteSpace(raw) ? null : raw;
                default:
                    return value.GetRawText();
            }
        }

        /// <summary>按列宽截断（超长直接报 22001，日志反而丢）</summary>
        private static string? Truncate(string? value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return value.Length <= max ? value : value[..max];
        }
    }
}
