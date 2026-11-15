using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Quartz;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.JobHost.Data;

/// <summary>任务保存请求（页面提交的 JSON）。</summary>
public sealed class JobSaveRequest
{
    /// <summary>主键；为空表示新增（页面以字符串提交，避免 JS 大整数精度丢失）。</summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? Id { get; set; }

    /// <summary>任务编码。</summary>
    public string? Code { get; set; }

    /// <summary>任务名称。</summary>
    public string? Name { get; set; }

    /// <summary>核心标识。</summary>
    public string? Core { get; set; }

    /// <summary>任务分组。</summary>
    public string? JobGroup { get; set; }

    /// <summary>Cron 表达式。</summary>
    public string? Cron { get; set; }

    /// <summary>服务地址（完整 http(s):// 前缀，例如 http://10.0.0.8:8080；空 = 用调度服务的 ApiBaseUrl）。</summary>
    public string? BaseUrl { get; set; }

    /// <summary>请求地址。</summary>
    public string? Url { get; set; }

    /// <summary>HTTP 方法。</summary>
    public string? HttpMethod { get; set; }

    /// <summary>请求参数。</summary>
    public string? Params { get; set; }

    /// <summary>附加请求头（JSON 对象文本）。</summary>
    public string? Headers { get; set; }

    /// <summary>授权方式。</summary>
    public int AuthType { get; set; }

    /// <summary>授权令牌；提交掩码或留空表示沿用原值。</summary>
    public string? AuthToken { get; set; }

    /// <summary>自定义请求头名（AuthType=2）。</summary>
    public string? AuthHeaderName { get; set; }

    /// <summary>
    /// 复制新增时的源任务 Id：新建（<c>Id</c> 为空）且该值大于 0 时，
    /// 若授权令牌留空或提交的是掩码，就沿用源任务库里的明文令牌——
    /// 列表接口只回掩码，前端拿不到明文，不能让它把 <c>******</c> 当令牌存进去。
    /// </summary>
    public decimal? CopyFromId { get; set; }

    /// <summary>超时秒数。</summary>
    public int TimeoutSeconds { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>备注。</summary>
    public string? Remark { get; set; }

    /// <summary>是否启用。</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>平台身份可指定目标租户；为空表示当前租户。</summary>
    public string? TenantId { get; set; }
}

/// <summary>任务列表项（页面渲染用）。</summary>
public sealed class JobView
{
    /// <summary>主键（以字符串下发，避免 JS 大整数精度丢失）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>编码。</summary>
    public string? Code { get; set; }

    /// <summary>名称。</summary>
    public string? Name { get; set; }

    /// <summary>核心标识。</summary>
    public string? Core { get; set; }

    /// <summary>分组。</summary>
    public string? JobGroup { get; set; }

    /// <summary>Cron。</summary>
    public string? Cron { get; set; }

    /// <summary>服务地址（空 = 用调度服务的 ApiBaseUrl）。</summary>
    public string? BaseUrl { get; set; }

    /// <summary>URL。</summary>
    public string? Url { get; set; }

    /// <summary>HTTP 方法。</summary>
    public string? HttpMethod { get; set; }

    /// <summary>请求参数。</summary>
    public string? Params { get; set; }

    /// <summary>附加请求头。</summary>
    public string? Headers { get; set; }

    /// <summary>授权方式数值。</summary>
    public int AuthType { get; set; }

    /// <summary>授权方式文案。</summary>
    public string AuthTypeText { get; set; } = string.Empty;

    /// <summary>授权令牌（掩码）。</summary>
    public string? AuthToken { get; set; }

    /// <summary>自定义请求头名。</summary>
    public string? AuthHeaderName { get; set; }

    /// <summary>超时秒数。</summary>
    public int TimeoutSeconds { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>备注。</summary>
    public string? Remark { get; set; }

    /// <summary>最近执行时间。</summary>
    public DateTime? LastRunTime { get; set; }

    /// <summary>下次执行时间。</summary>
    public DateTime? NextRunTime { get; set; }

    /// <summary>最近结果数值。</summary>
    public int LastStatus { get; set; }

    /// <summary>最近结果文案。</summary>
    public string LastStatusText { get; set; } = string.Empty;

    /// <summary>最近结果说明。</summary>
    public string? LastMessage { get; set; }

    /// <summary>执行次数。</summary>
    public int RunCount { get; set; }

    /// <summary>租户编码。</summary>
    public string? TenantId { get; set; }

    /// <summary>是否启用。</summary>
    public bool IsEnabled { get; set; }

    /// <summary>创建时间。</summary>
    public DateTime? CreatedTime { get; set; }

    /// <summary>更新时间。</summary>
    public DateTime? UpdatedTime { get; set; }
}

/// <summary>执行结果文案常量。</summary>
public static class JobTexts
{
    /// <summary>授权方式文案（越界时返回「未知」）。</summary>
    public static string AuthTypeText(int authType) => authType switch
    {
        0 => "无",
        1 => "Bearer",
        2 => "自定义请求头",
        3 => "Basic",
        _ => "未知"
    };

    /// <summary>最近结果文案。</summary>
    public static string StatusText(int status) => status switch
    {
        1 => "成功",
        2 => "失败",
        _ => "未执行"
    };
}

/// <summary>一次任务执行的落库结果。</summary>
public sealed class JobRunResult
{
    /// <summary>触发方式：Cron / Manual。</summary>
    public string TriggerType { get; set; } = "Cron";

    /// <summary>开始时间。</summary>
    public DateTime StartTime { get; set; }

    /// <summary>结束时间。</summary>
    public DateTime EndTime { get; set; }

    /// <summary>HTTP 状态码（0 表示未拿到响应）。</summary>
    public int StatusCode { get; set; }

    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; set; }

    /// <summary>实际调用的完整地址（含 http(s)://主机:端口 与查询串）。</summary>
    public string? FullUrl { get; set; }

    /// <summary>实际发出去的参数：GET 是查询串，其余方法是请求体原文。</summary>
    public string? RequestParams { get; set; }

    /// <summary>结果说明。</summary>
    public string? Message { get; set; }

    /// <summary>下次执行时间（由调度器给出，可为空）。</summary>
    public DateTime? NextRunTime { get; set; }

    /// <summary>耗时（毫秒）。</summary>
    public long DurationMs => (long)(EndTime - StartTime).TotalMilliseconds;
}

/// <summary>
/// SYS_JOB / SYS_JOB_LOG 的读写与校验（校验规则与 BaseCore 的 <c>SysJobService</c> 保持一致）。
/// </summary>
public sealed class JobStore
{
    /// <summary>超时下限（秒）。</summary>
    public const int MinTimeoutSeconds = 1;

    /// <summary>超时上限（秒）。</summary>
    public const int MaxTimeoutSeconds = 600;

    /// <summary>重试上限。</summary>
    public const int MaxRetryCount = 10;

    /// <summary>AuthType=2 时的默认请求头名。</summary>
    public const string DefaultAuthHeaderName = "X-Api-Token";

    /// <summary>令牌掩码。</summary>
    public const string MaskedToken = "******";

    /// <summary>令牌最大长度。</summary>
    public const int MaxAuthTokenLength = 2000;

    private const int MaxMessageLength = 1000;

    private static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "DELETE"];

    private readonly IJobDatabase _database;
    private readonly ILogger<JobStore> _logger;
    private readonly JobReportClient _reportClient;

    /// <summary>构造。</summary>
    public JobStore(IJobDatabase database, ILogger<JobStore> logger, JobReportClient reportClient)
    {
        _database = database;
        _logger = logger;
        _reportClient = reportClient;
    }

    private ISqlSugarClient Db => _database.Db;

    /// <summary>读取所有可调度任务（跨租户：调度不区分租户）。</summary>
    public async Task<List<SysJob>> GetSchedulableJobsAsync(CancellationToken cancellationToken = default)
    {
        return await Db.Queryable<SysJob>()
            .Where(x => !x.IsDeleted && x.IsEnabled)
            .ToListAsync(cancellationToken);
    }

    /// <summary>按 Id 读取任务（调度器执行时用）。</summary>
    public async Task<SysJob?> FindJobAsync(decimal id, CancellationToken cancellationToken = default)
    {
        return await Db.Queryable<SysJob>()
            .Where(x => x.Id == id && !x.IsDeleted)
            .FirstAsync(cancellationToken);
    }

    /// <summary>
    /// 任务列表（快捷查询 + 分页）：平台身份看全部租户，其它身份只看当前租户。
    /// </summary>
    /// <param name="tenantId">当前租户编码（非平台身份时强制过滤）。</param>
    /// <param name="platform">是否平台身份（跨租户）。</param>
    /// <param name="keyword">关键字：模糊匹配编码 / 名称 / 请求地址；空表示不过滤。</param>
    /// <param name="pageIndex">页码，从 1 开始。</param>
    /// <param name="pageSize">每页条数（1–200）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<JobQueryResult> QueryAsync(
        string tenantId,
        bool platform,
        string? keyword,
        int pageIndex,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        pageIndex = pageIndex < 1 ? 1 : pageIndex;
        pageSize = pageSize is < 1 or > 200 ? 15 : pageSize;
        var text = (keyword ?? string.Empty).Trim();

        var query = Db.Queryable<SysJob>()
            .Where(x => !x.IsDeleted)
            .WhereIF(!platform, x => x.TenantId == tenantId)
            .WhereIF(text.Length > 0, x => x.Code!.Contains(text) || x.Name!.Contains(text) || x.Url!.Contains(text));

        // 先算总数再取当页：SqlSugar 的 Count 不会带上 OrderBy，这里显式分段避免依赖 ToPageListAsync 的重载。
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(x => x.Code)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new JobQueryResult
        {
            Items = rows.Select(ToView).ToList(),
            Total = total,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    /// <summary>某个任务的执行日志（最多 100 条）。</summary>
    public async Task<List<SysJobLog>> GetLogsAsync(decimal jobId, string tenantId, bool platform, CancellationToken cancellationToken = default)
    {
        return await Db.Queryable<SysJobLog>()
            .Where(x => x.JobId == jobId && !x.IsDeleted)
            .WhereIF(!platform, x => x.TenantId == tenantId)
            .OrderByDescending(x => x.StartTime)
            .Take(100)
            .ToListAsync(cancellationToken);
    }

    /// <summary>保存（新增或修改）任务；返回 (<c>true</c>, 空) 表示成功。</summary>
    public async Task<(bool Ok, string? Error)> SaveAsync(
        JobSaveRequest request,
        string tenantId,
        decimal? userId,
        bool platform,
        CancellationToken cancellationToken = default)
    {
        var code = (request.Code ?? string.Empty).Trim();
        if (code.Length == 0)
        {
            return (false, "任务编码不能为空！");
        }

        if (code.Length > 20)
        {
            return (false, "任务编码不能超过 20 个字符！");
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            name = code;
        }

        if (name.Length > 20)
        {
            return (false, "任务名称不能超过 20 个字符！");
        }

        var cron = (request.Cron ?? string.Empty).Trim();
        if (cron.Length == 0)
        {
            return (false, "Cron 表达式不能为空！");
        }

        if (!CronExpression.IsValidExpression(cron))
        {
            return (false, "Cron 表达式不合法，Quartz 格式示例：0 0/5 * * * ?（每 5 分钟执行一次）。");
        }

        // 服务地址：可选；填了就是外部系统（IP:端口 + 路径前缀），URL 只写相对路径。
        var baseUrl = (request.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (baseUrl.Length > 0
            && !baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "服务地址要写完整前缀，例如 http://10.0.0.8:8080（不填则用调度服务的默认地址）。");
        }

        if (baseUrl.Length > 300)
        {
            return (false, "服务地址不能超过 300 个字符！");
        }

        var url = (request.Url ?? string.Empty).Trim();
        if (url.Length == 0)
        {
            return (false, "请求地址不能为空！");
        }

        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith('/'))
        {
            return (false, "请求地址必须是 http://、https:// 开头的绝对地址，或以 / 开头的相对地址！");
        }

        var method = (request.HttpMethod ?? string.Empty).Trim().ToUpperInvariant();
        if (method.Length == 0)
        {
            method = "POST";
        }

        if (!AllowedMethods.Contains(method))
        {
            return (false, "HTTP 方法只能是 GET、POST、PUT、DELETE！");
        }

        if (request.TimeoutSeconds < MinTimeoutSeconds || request.TimeoutSeconds > MaxTimeoutSeconds)
        {
            return (false, $"超时时间必须在 {MinTimeoutSeconds}-{MaxTimeoutSeconds} 秒之间！");
        }

        if (request.RetryCount < 0 || request.RetryCount > MaxRetryCount)
        {
            return (false, $"重试次数必须在 0-{MaxRetryCount} 之间！");
        }

        var headers = (request.Headers ?? string.Empty).Trim();
        if (headers.Length > 0 && !IsJsonObject(headers))
        {
            return (false, "附加请求头必须是 JSON 对象文本，例如 {\"X-Trace\":\"abc\"}。");
        }

        if (request.AuthType is < 0 or > 3)
        {
            return (false, "授权方式不合法！");
        }

        var authToken = (request.AuthToken ?? string.Empty).Trim();
        var authHeaderName = (request.AuthHeaderName ?? string.Empty).Trim();

        if (request.AuthType == 0)
        {
            authToken = string.Empty;
            authHeaderName = string.Empty;
        }
        else
        {
            if (authHeaderName.Length > 50)
            {
                return (false, "自定义请求头名不能超过 50 个字符！");
            }

            if (request.AuthType == 2)
            {
                if (authHeaderName.Length == 0)
                {
                    authHeaderName = DefaultAuthHeaderName;
                }
            }
            else
            {
                authHeaderName = string.Empty;
            }
        }

        var isEdit = request.Id is > 0;
        SysJob? entity = null;
        if (isEdit)
        {
            entity = await FindJobAsync(request.Id!.Value, cancellationToken);
            if (entity is null)
            {
                return (false, "任务不存在或已被删除！");
            }

            if (!platform && !string.Equals(entity.TenantId, tenantId, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "无权操作其它租户的任务！");
            }
        }

        var targetTenant = entity?.TenantId ?? tenantId;

        // 复制新增：记住源任务，授权令牌没填（或只回传了掩码）时从它那里沿用明文。
        SysJob? copySource = null;
        if (!isEdit && request.CopyFromId is > 0)
        {
            copySource = await FindJobAsync(request.CopyFromId.Value, cancellationToken);
            if (copySource is not null
                && !platform
                && !string.Equals(copySource.TenantId, tenantId, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "无权复制其它租户的任务！");
            }
        }

        if (platform)
        {
            var wanted = (request.TenantId ?? string.Empty).Trim();
            if (wanted.Length > 0)
            {
                targetTenant = wanted;
            }
        }

        // 平台身份新增任务必须写明归属租户。不写的话 targetTenant 会落到平台自身的 PLATFORM，
        // 而各租户的列表都按自己的租户过滤，这条任务从此谁都看不到（只有平台「全部租户」视角能看见），
        // 等于把配置写丢了。编辑沿用的是原行的租户，不受这条限制。
        if (platform && !isEdit && string.IsNullOrWhiteSpace((request.TenantId ?? string.Empty).Trim()))
        {
            return (false, "平台身份新增任务时必须填写租户编码：留空会记到平台自身（PLATFORM），各租户都看不到。");
        }

        if (string.IsNullOrWhiteSpace(targetTenant))
        {
            return (false, "租户编码不能为空！");
        }

        // 令牌：提交掩码或空 = 沿用库里的原值（编辑时）
        if (request.AuthType != 0)
        {
            if (authToken.Length == 0 || authToken == MaskedToken)
            {
                authToken = entity?.AuthToken ?? copySource?.AuthToken ?? string.Empty;
            }

            if (authToken.Length == 0)
            {
                return (false, "选择授权方式后必须填写授权令牌！");
            }

            if (authToken.Length > MaxAuthTokenLength)
            {
                return (false, $"授权令牌不能超过 {MaxAuthTokenLength} 个字符！");
            }
        }

        // 编码在租户内唯一（软删行也占唯一索引，所以这里连已删除的一起查）
        var duplicated = await Db.Queryable<SysJob>()
            .Where(x => x.TenantId == targetTenant && x.Code == code)
            .WhereIF(isEdit, x => x.Id != request.Id!.Value)
            .AnyAsync(cancellationToken);

        if (duplicated)
        {
            return (false, $"任务编码 {code} 在该租户下已存在（可能存在已删除的同编码任务，请换一个编码）！");
        }

        var now = DateTime.Now;

        if (entity is null)
        {
            entity = new SysJob
            {
                Id = YitIdHelper.NextId(),
                TenantId = targetTenant,
                CreatedId = userId ?? 0,
                CreatedTime = now,
                IsDeleted = false
            };
        }

        entity.Code = code;
        entity.Name = name;
        entity.Core = TrimOrNull(request.Core);
        entity.JobGroup = TrimOrNull(request.JobGroup);
        entity.Cron = cron;
        entity.BaseUrl = baseUrl.Length == 0 ? null : baseUrl;
        entity.Url = url;
        entity.HttpMethod = method;
        entity.Params = TrimOrNull(request.Params);
        entity.Headers = headers.Length == 0 ? null : headers;
        entity.AuthType = request.AuthType;
        entity.AuthToken = authToken.Length == 0 ? null : authToken;
        entity.AuthHeaderName = authHeaderName.Length == 0 ? null : authHeaderName;
        entity.TimeoutSeconds = request.TimeoutSeconds;
        entity.RetryCount = request.RetryCount;
        entity.Remark = TrimOrNull(request.Remark);
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedId = userId ?? 0;
        entity.UpdatedTime = now;

        try
        {
            if (isEdit)
            {
                await Db.Updateable(entity).ExecuteCommandAsync(cancellationToken);
            }
            else
            {
                await Db.Insertable(entity).ExecuteCommandAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存任务失败：{Code}", code);
            return (false, "保存任务失败：" + ex.Message);
        }

        return (true, null);
    }

    /// <summary>软删除任务。</summary>
    public async Task<(bool Ok, string? Error)> DeleteAsync(
        decimal id,
        string tenantId,
        bool platform,
        decimal? userId,
        CancellationToken cancellationToken = default)
    {
        var entity = await FindJobAsync(id, cancellationToken);
        if (entity is null)
        {
            return (false, "任务不存在或已被删除！");
        }

        if (!platform && !string.Equals(entity.TenantId, tenantId, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "无权操作其它租户的任务！");
        }

        var affected = await Db.Updateable<SysJob>()
            .SetColumns(x => x.IsDeleted == true)
            .SetColumns(x => x.IsEnabled == false)
            .SetColumns(x => x.UpdatedId == (userId ?? 0))
            .SetColumns(x => x.UpdatedTime == DateTime.Now)
            .Where(x => x.Id == id && !x.IsDeleted)
            .ExecuteCommandAsync(cancellationToken);

        if (affected == 0)
        {
            return (false, "任务不存在或已被删除！");
        }

        return (true, null);
    }

    /// <summary>启用/停用任务；<paramref name="enabled"/> 为空表示取反。</summary>
    public async Task<(bool Ok, string? Error, bool Enabled)> ToggleAsync(
        decimal id,
        string tenantId,
        bool platform,
        decimal? userId,
        bool? enabled,
        CancellationToken cancellationToken = default)
    {
        var entity = await FindJobAsync(id, cancellationToken);
        if (entity is null)
        {
            return (false, "任务不存在或已被删除！", false);
        }

        if (!platform && !string.Equals(entity.TenantId, tenantId, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "无权操作其它租户的任务！", false);
        }

        var target = enabled ?? !entity.IsEnabled;

        var affected = await Db.Updateable<SysJob>()
            .SetColumns(x => x.IsEnabled == target)
            .SetColumns(x => x.UpdatedId == (userId ?? 0))
            .SetColumns(x => x.UpdatedTime == DateTime.Now)
            .Where(x => x.Id == id && !x.IsDeleted)
            .ExecuteCommandAsync(cancellationToken);

        if (affected == 0)
        {
            return (false, "任务不存在或已被删除！", entity.IsEnabled);
        }

        return (true, null, target);
    }

    /// <summary>回写下次执行时间。</summary>
    public async Task UpdateNextRunTimeAsync(decimal id, DateTime? nextRunTime, CancellationToken cancellationToken = default)
    {
        try
        {
            await Db.Updateable<SysJob>()
                .SetColumns(x => x.NextRunTime == nextRunTime)
                .Where(x => x.Id == id && !x.IsDeleted)
                .ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // 回写失败不影响调度
            _logger.LogWarning(ex, "回写下次执行时间失败：{JobId}", id);
        }
    }

    /// <summary>
    /// 抢占「执行中」：只有当前不是执行中（<c>RUNNINGSTATUS = 0</c>）才算抢到，顺带记下开始时间。
    /// </summary>
    /// <remarks>
    /// 这条带条件的 UPDATE 就是并发闸门：定时触发与「立即执行」可能同时落到同一个任务上，
    /// 抢不到说明上一次还没跑完，调用方必须跳过本次（界面显示「执行中」）。
    /// 进程被强杀残留的 1 由 <see cref="ResetRunningAsync"/> 在调度服务启动时复位。
    /// </remarks>
    /// <param name="id">任务主键</param>
    /// <param name="startedAt">本次开始时间</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>抢到返回 true；正在执行中、任务不存在或写库失败返回 false（失败即不执行）。</returns>
    public async Task<bool> TryMarkRunningAsync(decimal id, DateTime startedAt, CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = await Db.Updateable<SysJob>()
                .SetColumns(x => new SysJob { RuntimeStatus = 1, RunningSince = startedAt })
                .Where(x => x.Id == id && !x.IsDeleted && x.RuntimeStatus == 0)
                .ExecuteCommandAsync(cancellationToken);

            return rows > 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写入「执行中」状态失败：{JobId}", id);
            return false;
        }
    }

    /// <summary>执行完成（成功或失败）后复位「正常」。</summary>
    public async Task ClearRunningAsync(decimal id, CancellationToken cancellationToken = default)
    {
        try
        {
            await Db.Updateable<SysJob>()
                .SetColumns(x => new SysJob { RuntimeStatus = 0, RunningSince = null })
                .Where(x => x.Id == id && !x.IsDeleted)
                .ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "复位运行状态失败：{JobId}", id);
        }
    }

    /// <summary>
    /// 调度服务启动时把所有残留的「执行中」复位成「正常」：
    /// 上一个进程被强杀时来不及复位，留着会让界面一直显示「执行中」。
    /// </summary>
    public async Task<int> ResetRunningAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await Db.Updateable<SysJob>()
                .SetColumns(x => new SysJob { RuntimeStatus = 0, RunningSince = null })
                .Where(x => x.RuntimeStatus != 0)
                .ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "复位历史运行状态失败：{Message}", ex.Message);
            return 0;
        }
    }

    /// <summary>
    /// 认领「立即执行」请求：查出 RUNNOWTIME 非空的任务，用带条件的 UPDATE 把该列置空，
    /// 置空成功（影响行数 &gt; 0）的那个调用方才执行，多个调度实例同时轮询也只会跑一次。
    /// </summary>
    public async Task<List<SysJob>> ClaimManualJobsAsync(CancellationToken cancellationToken = default)
    {
        List<SysJob> pending;
        try
        {
            pending = await Db.Queryable<SysJob>()
                .Where(x => !x.IsDeleted && x.RunNowTime != null)
                .Take(20)
                .ToListAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询手动触发请求失败：{Message}", ex.Message);
            return [];
        }

        var claimed = new List<SysJob>(pending.Count);
        foreach (var job in pending)
        {
            var expected = job.RunNowTime;
            if (expected is null)
            {
                continue;
            }

            try
            {
                var rows = await Db.Updateable<SysJob>()
                    .SetColumns(x => new SysJob { RunNowTime = null })
                    .Where(x => x.Id == job.Id && x.RunNowTime == expected.Value)
                    .ExecuteCommandAsync(cancellationToken);

                if (rows > 0)
                {
                    job.RunNowTime = null;
                    claimed.Add(job);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "认领手动触发请求失败：{JobId}", job.Id);
            }
        }

        return claimed;
    }

    /// <summary>
    /// 回写一次执行结果：优先调 BaseCore 的 <c>/api/UiJobReport/Report</c>（汇总 + 明细入队），失败才直写库。
    /// </summary>
    /// <remarks>
    /// 优先走接口是因为任务日志要经过 <c>basecore.job.log</c> 队列异步落库（高频任务不把调度线程耗在写库上），
    /// 且落库策略由 BaseCore 单点控制；直写保留为兜底——单机试跑不配令牌、或 BaseCore 短暂不可用时日志照旧能落库。
    /// </remarks>
    public async Task RecordAsync(SysJob job, JobRunResult result, CancellationToken cancellationToken = default)
    {
        if (await _reportClient.ReportAsync(job, result, cancellationToken))
        {
            return;
        }

        var message = Truncate(result.Message, MaxMessageLength);
        var status = result.IsSuccess ? 1 : 2;

        try
        {
            await Db.Updateable<SysJob>()
                .SetColumns(x => x.LastRunTime == result.StartTime)
                .SetColumns(x => x.LastStatus == status)
                .SetColumns(x => x.LastMessage == message)
                .SetColumns(x => x.RunCount == x.RunCount + 1)
                .SetColumns(x => x.NextRunTime == result.NextRunTime)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .Where(x => x.Id == job.Id && !x.IsDeleted)
                .ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "回写任务执行结果失败：{JobId} {Code}", job.Id, job.Code);
        }

        try
        {
            await Db.Insertable(new SysJobLog
            {
                Id = YitIdHelper.NextId(),
                JobId = job.Id,
                JobCode = job.Code,
                JobName = job.Name,
                Core = job.Core,
                Url = job.Url,
                FullUrl = Truncate(result.FullUrl, 500),
                RequestParams = result.RequestParams,
                HttpMethod = job.HttpMethod,
                TriggerType = result.TriggerType,
                StartTime = result.StartTime,
                EndTime = result.EndTime,
                DurationMs = result.DurationMs,
                StatusCode = result.StatusCode,
                IsSuccess = result.IsSuccess,
                Message = message,
                TenantId = job.TenantId,
                OrgId = job.OrgId,
                IsEnabled = true,
                IsDeleted = false,
                // createdid 是 NOT NULL：调度服务没有登录用户，沿用任务创建人（任务被删也保留原值，0 表示系统）。
                CreatedId = job.CreatedId ?? 0,
                CreatedTime = DateTime.Now
            }).ExecuteCommandAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "写入任务执行日志失败：{JobId} {Code}", job.Id, job.Code);
        }
    }

    /// <summary>判断租户是否存在（登录代理与令牌校验用）。</summary>
    public async Task<SysTenantInfo?> FindTenantAsync(string tenantCode, CancellationToken cancellationToken = default)
    {
        var code = (tenantCode ?? string.Empty).Trim();
        if (code.Length == 0)
        {
            return null;
        }

        return await Db.Queryable<SysTenantInfo>()
            .Where(x => x.Code == code && !x.IsDeleted)
            .FirstAsync(cancellationToken);
    }

    /// <summary>实体 → 列表项（令牌做掩码）。</summary>
    public static JobView ToView(SysJob entity) => new()
    {
        Id = entity.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Code = entity.Code,
        Name = entity.Name,
        Core = entity.Core,
        JobGroup = entity.JobGroup,
        Cron = entity.Cron,
        BaseUrl = entity.BaseUrl,
        Url = entity.Url,
        HttpMethod = entity.HttpMethod,
        Params = entity.Params,
        Headers = entity.Headers,
        AuthType = entity.AuthType,
        AuthTypeText = JobTexts.AuthTypeText(entity.AuthType),
        AuthToken = string.IsNullOrEmpty(entity.AuthToken) ? null : MaskedToken,
        AuthHeaderName = entity.AuthHeaderName,
        TimeoutSeconds = entity.TimeoutSeconds,
        RetryCount = entity.RetryCount,
        Remark = entity.Remark,
        LastRunTime = entity.LastRunTime,
        NextRunTime = entity.NextRunTime,
        LastStatus = entity.LastStatus,
        LastStatusText = JobTexts.StatusText(entity.LastStatus),
        LastMessage = entity.LastMessage,
        RunCount = entity.RunCount,
        TenantId = entity.TenantId,
        IsEnabled = entity.IsEnabled,
        CreatedTime = entity.CreatedTime,
        UpdatedTime = entity.UpdatedTime
    };

    private static string? TrimOrNull(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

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
/// 任务列表的分页结果（快捷查询条 + 分页控件用）。
/// </summary>
public sealed class JobQueryResult
{
    /// <summary>当前页的数据。</summary>
    public List<JobView> Items { get; set; } = [];

    /// <summary>过滤后的总条数。</summary>
    public int Total { get; set; }

    /// <summary>当前页码（从 1 开始）。</summary>
    public int PageIndex { get; set; } = 1;

    /// <summary>每页条数。</summary>
    public int PageSize { get; set; } = 20;
}
