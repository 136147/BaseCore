using Furion.FriendlyException;
using Quartz;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// SysJob服务（定时任务配置）
    /// </summary>
    /// <remarks>
    /// 这一层只负责「配置的正确性」：Cron 能不能被 Quartz 解析、URL/方法/超时/重试是否合法、编码是否重复。
    /// 真正按点触发、发 HTTP、回写执行结果是 <c>BaseCore.JobHost</c> 的事——那个宿主读本表建 Cron 触发器，
    /// 执行完调 <c>POST /api/UiJobReport/Report</c>（定时任务令牌）把结果写回 SYS_JOB / SYS_JOB_LOG。
    /// 所以这里的改动是「配置即生效」：调度侧定时拉取并按签名比对重建触发器，不需要重启。
    /// </remarks>
    public class SysJobService : BaseServiceT<SysJob, SysJobSaveDto, SysJobOutDto, SysJobSearchDto>, ISysJobService
    {
        /// <summary>允许的请求方式</summary>
        private static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "DELETE"];

        /// <summary>超时秒数下限</summary>
        public const int MinTimeoutSeconds = 1;

        /// <summary>超时秒数上限（再长就不该用同步 HTTP 做定时任务了）</summary>
        public const int MaxTimeoutSeconds = 600;

        /// <summary>失败重试次数上限</summary>
        public const int MaxRetryCount = 10;

        /// <summary>授权凭据在列表里的掩码（提交掩码=沿用库里原值，避免每次编辑都要重填令牌）</summary>
        public const string MaskedToken = "******";

        /// <summary>自定义授权头的默认头名</summary>
        public const string DefaultAuthHeaderName = "X-Api-Token";

        public SysJobService()
        {
        }

        /// <summary>
        /// 按主键取详情：授权凭据同样打码（编辑弹窗回填用掩码 = 沿用原值，不会把明文带到浏览器）
        /// </summary>
        public override async Task<SysJobOutDto> GetByIdAsync(decimal id)
        {
            var dto = await base.GetByIdAsync(id);

            if (dto is not null)
            {
                dto.LastStatusText = DescribeStatus(dto.LastStatus);
                dto.AuthTypeText = SysJobAuthType.Describe(dto.AuthType);
                dto.RuntimeStatusText = SysJobRuntimeStatus.Describe(dto.RuntimeStatus);
                dto.AuthToken = string.IsNullOrWhiteSpace(dto.AuthToken) ? null : MaskedToken;
            }

            return dto!;
        }

        /// <summary>
        /// 获取分页列表：把 LastStatus 翻成界面文案，并给授权凭据打码
        /// </summary>
        public override async Task<PagedRes<SysJobOutDto>> GetPageListAsync(SysJobSearchDto data, bool withTenant = true)
        {
            var result = await base.GetPageListAsync(data, withTenant);

            if (result?.Datas is { Count: > 0 } rows)
            {
                foreach (var row in rows)
                {
                    row.LastStatusText = DescribeStatus(row.LastStatus);
                    row.AuthTypeText = SysJobAuthType.Describe(row.AuthType);
                    row.RuntimeStatusText = SysJobRuntimeStatus.Describe(row.RuntimeStatus);
                    // 令牌明文只在保存时进入，之后列表一律回掩码：页面拿不到别人的令牌原文
                    row.AuthToken = string.IsNullOrWhiteSpace(row.AuthToken) ? null : MaskedToken;
                }
            }

            return result!;
        }

        /// <summary>
        /// 新增前校验
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysJobSaveDto data)
        {
            // 「复制」新增：列表里的授权凭据只有掩码（JobHost 页面同样这么做），新任务要沿用源任务的令牌
            // 只能由服务端取明文。来源任务必须在本租户内——跨租户复制一律拒绝，不让人拿别人的令牌建任务。
            if (data.CopyFromId is > 0)
            {
                var hasSource = await Db.Queryable<SysJob>()
                    .NotDel()
                    .WithTenant()
                    .Where(x => x.Id == data.CopyFromId)
                    .AnyAsync();

                if (!hasSource)
                {
                    return (false, "复制来源任务不存在或无权访问！");
                }

                if (IsMaskedOrEmpty(data.AuthToken))
                {
                    var source = await Db.Queryable<SysJob>()
                        .NotDel()
                        .WithTenant()
                        .Where(x => x.Id == data.CopyFromId)
                        .Select(x => new SysJob { AuthToken = x.AuthToken, AuthHeaderName = x.AuthHeaderName })
                        .FirstAsync();

                    data.AuthToken = source?.AuthToken;
                    if (string.IsNullOrWhiteSpace(data.AuthHeaderName))
                    {
                        data.AuthHeaderName = source?.AuthHeaderName;
                    }
                }
            }

            var (ok, message) = ValidateFields(data);
            if (!ok)
            {
                return (false, message);
            }

            var code = data.Code!;
            var alive = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.Code == code)
                .AnyAsync();

            if (alive)
            {
                return (false, $"任务编码 {code} 已存在！");
            }

            // 软删行仍占着 (Code,TenantId) 唯一索引：直接拒绝并提示，交给人决定是恢复还是换编码。
            var removed = await Db.Queryable<SysJob>()
                .Where(x => x.Code == code && x.IsDeleted)
                .AnyAsync();

            if (removed)
            {
                return (false, $"任务编码 {code} 曾被删除（仍占用唯一索引），请改用其他编码。");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改前校验（编码唯一性排除自身）
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysJobSaveDto data)
        {
            // 列表回显的是掩码：留空或提交掩码 = 沿用库里已有的凭据，避免改个备注就要把令牌重填一遍
            if (data.Id > 0 && IsMaskedOrEmpty(data.AuthToken))
            {
                var existingToken = await Db.Queryable<SysJob>()
                    .NotDel()
                    .Where(x => x.Id == data.Id)
                    .Select(x => x.AuthToken)
                    .FirstAsync();

                data.AuthToken = existingToken;
            }

            var (ok, message) = ValidateFields(data);
            if (!ok)
            {
                return (false, message);
            }

            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (true, string.Empty);
            }

            var code = data.Code.Trim();
            var duplicated = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.Id != data.Id && x.Code == code)
                .AnyAsync();

            return duplicated ? (false, $"任务编码 {code} 已存在！") : (true, string.Empty);
        }

        /// <summary>
        /// 启用/停用任务（停用的任务调度侧不建触发器）
        /// </summary>
        /// <param name="id">任务主键</param>
        /// <param name="enabled">是否启用</param>
        /// <returns>是否更新成功（任务不存在或无权访问时返回 false）</returns>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var exists = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.Id == id)
                .AnyAsync();

            if (!exists)
            {
                return false;
            }

            var rows = await Db.Updateable<SysJob>()
                .SetColumns(x => x.IsEnabled == enabled)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .Where(x => x.Id == id && !x.IsDeleted)
                .ExecuteCommandAsync();

            return rows > 0;
        }

        /// <summary>
        /// 立即执行一次：只写一个「手动触发时间」，由调度服务（JobHost）在几秒内看到并执行
        /// </summary>
        /// <remarks>
        /// 不在这里直接发 HTTP 请求：BaseCore 可能根本没启用内置调度（JobHost 单独部署），
        /// 也可能同时有多个 BaseCore 实例；把请求写进 SYS_JOB.RUNNOWTIME 交给调度侧认领，
        /// 两种部署形态都只会有一次执行（认领是「带条件的 UPDATE」）。
        /// </remarks>
        public async Task<bool> TriggerAsync(decimal id)
        {
            var job = await Db.Queryable<SysJob>()
                .NotDel()
                .Where(x => x.Id == id)
                .FirstAsync();

            if (job is null)
            {
                return false;
            }

            // 并发闸门：正在执行中的任务直接报错，别让用户以为点了没反应
            if (job.RuntimeStatus == SysJobRuntimeStatus.Running)
            {
                throw Oops.Oh("任务正在执行中，请等本次执行结束后再触发！");
            }

            // 上一条「立即执行」还没被调度侧认领时再点，会把两次执行叠在一起
            if (job.RunNowTime is not null)
            {
                throw Oops.Oh("该任务已有一条「立即执行」请求在排队，请稍后再试。");
            }

            var now = DateTime.Now;
            // 条件 UPDATE 兜底：刚查完就被别的实例触发/开始执行时，这里影响行数为 0
            var rows = await Db.Updateable<SysJob>()
                .SetColumns(x => x.RunNowTime == now)
                .SetColumns(x => x.UpdatedTime == now)
                .Where(x => x.Id == id && !x.IsDeleted && x.RuntimeStatus == SysJobRuntimeStatus.Normal && x.RunNowTime == null)
                .ExecuteCommandAsync();

            if (rows == 0)
            {
                throw Oops.Oh("任务正在执行中或已有「立即执行」在排队，本次触发未提交。");
            }

            return true;
        }

        /// <summary>
        /// 最后执行结果文案（界面列用）
        /// </summary>
        public static string DescribeStatus(int status) => status switch
        {
            SysJobStatus.Success => "成功",
            SysJobStatus.Failed => "失败",
            _ => "未运行"
        };

        /// <summary>
        /// 字段校验：编码/名称/Cron/URL/方法/超时/重试/请求头
        /// </summary>
        /// <remarks>
        /// Cron 用 Quartz 自己的 <see cref="CronExpression.IsValidExpression"/> 判定，和调度侧实际跑的引擎完全一致，
        /// 避免这里放过、调度侧解析失败后任务静默不跑。
        /// </remarks>
        private static (bool Ok, string Message) ValidateFields(SysJobSaveDto data)
        {
            data.Code = data.Code?.Trim();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (false, "任务编码不能为空！");
            }

            if (data.Code.Length > 20)
            {
                return (false, "任务编码不能超过 20 个字符！");
            }

            data.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name.Trim();
            if (data.Name.Length > 20)
            {
                return (false, "任务名称不能超过 20 个字符！");
            }

            if (string.IsNullOrWhiteSpace(data.Cron))
            {
                return (false, "Cron 表达式不能为空！");
            }

            var cron = data.Cron.Trim();
            if (!CronExpression.IsValidExpression(cron))
            {
                return (false, $"Cron 表达式不合法：{cron}（示例：0 0/5 * * * ? 表示每 5 分钟一次）");
            }

            data.Cron = cron;

            // 服务地址：可选。填了就是外部接口（IP:端口 + 路径前缀），URL 只写相对路径；
            // 不填相对路径落到调度服务自己的 JobHost:ApiBaseUrl（调本平台接口的常见写法）。
            data.BaseUrl = string.IsNullOrWhiteSpace(data.BaseUrl) ? null : data.BaseUrl.Trim();
            if (data.BaseUrl is not null)
            {
                if (data.BaseUrl.Length > 300)
                {
                    return (false, "服务地址不能超过 300 个字符！");
                }

                if (!data.BaseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    && !data.BaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "服务地址要写完整前缀，例如 http://10.0.0.8:8080（不填则用调度服务的默认地址）！");
                }

                data.BaseUrl = data.BaseUrl.TrimEnd('/');
            }

            if (string.IsNullOrWhiteSpace(data.Url))
            {
                return (false, "请求地址不能为空！");
            }

            var url = data.Url.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith('/'))
            {
                return (false, "请求地址要写以 / 开头的接口路径，或以 http:// / https:// 开头的完整地址！");
            }

            data.Url = url;

            var method = string.IsNullOrWhiteSpace(data.HttpMethod) ? "POST" : data.HttpMethod.Trim().ToUpperInvariant();
            if (!AllowedMethods.Contains(method))
            {
                return (false, $"请求方式只支持 {string.Join(" / ", AllowedMethods)}！");
            }

            data.HttpMethod = method;

            if (data.TimeoutSeconds < MinTimeoutSeconds || data.TimeoutSeconds > MaxTimeoutSeconds)
            {
                return (false, $"超时秒数需在 {MinTimeoutSeconds} - {MaxTimeoutSeconds} 之间！");
            }

            if (data.RetryCount < 0 || data.RetryCount > MaxRetryCount)
            {
                return (false, $"失败重试次数需在 0 - {MaxRetryCount} 之间！");
            }

            if (!string.IsNullOrWhiteSpace(data.Headers) && !IsJsonObject(data.Headers))
            {
                return (false, "请求头必须是 JSON 对象，例如 {\"X-Biz-Tenant\":\"T001\"}！");
            }

            // 授权：无授权时清空凭据与头名；需要授权时凭据必填，自定义头必须有头名
            if (!SysJobAuthType.All.Any(x => x.Value == data.AuthType))
            {
                return (false, "授权方式不合法！");
            }

            data.AuthToken = string.IsNullOrWhiteSpace(data.AuthToken) ? null : data.AuthToken.Trim();
            data.AuthHeaderName = string.IsNullOrWhiteSpace(data.AuthHeaderName) ? null : data.AuthHeaderName.Trim();

            if (data.AuthType == SysJobAuthType.None)
            {
                data.AuthToken = null;
                data.AuthHeaderName = null;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(data.AuthToken))
                {
                    return (false, $"授权方式为「{SysJobAuthType.Describe(data.AuthType)}」时，授权凭据不能为空！");
                }

                if (data.AuthToken!.Length > 2000)
                {
                    return (false, "授权凭据不能超过 2000 个字符！");
                }

                if (data.AuthType == SysJobAuthType.ApiHeader)
                {
                    data.AuthHeaderName ??= DefaultAuthHeaderName;
                    if (data.AuthHeaderName.Length > 50)
                    {
                        return (false, "授权头名称不能超过 50 个字符！");
                    }
                }
                else
                {
                    data.AuthHeaderName = null;
                }
            }

            data.Core = string.IsNullOrWhiteSpace(data.Core) ? null : data.Core.Trim();
            data.JobGroup = string.IsNullOrWhiteSpace(data.JobGroup) ? null : data.JobGroup.Trim();

            return (true, string.Empty);
        }

        /// <summary>
        /// 是否是「空 / 掩码」的授权凭据（这两种情况都表示沿用库里原值）
        /// </summary>
        private static bool IsMaskedOrEmpty(string? token) =>
            string.IsNullOrWhiteSpace(token) || string.Equals(token.Trim(), MaskedToken, StringComparison.Ordinal);

        /// <summary>
        /// 是否是 JSON 对象（请求头允许留空，但填了就必须是对象，调度侧要按字段名逐个设置）
        /// </summary>
        private static bool IsJsonObject(string text)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.ValueKind == JsonValueKind.Object;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// SysJob服务接口
    /// </summary>
    public interface ISysJobService : IBaseServiceT<SysJob, SysJobSaveDto, SysJobOutDto, SysJobSearchDto>
    {
        /// <summary>
        /// 启用/停用任务
        /// </summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);

        /// <summary>
        /// 立即执行一次（写手动触发时间，交给调度服务认领执行）
        /// </summary>
        Task<bool> TriggerAsync(decimal id);
    }
}
