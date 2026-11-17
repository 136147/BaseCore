using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using LogHelper;
using SqlSugar;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表数据集服务：本地库 / 外部库 / HTTP 三类数据集的增删改查与试跑
/// </summary>
/// <remarks>
/// 试跑接口只跑「已保存」的数据集，避免前端把任意 SQL 直接提交到服务端执行；
/// 新增数据集弹窗里的「先验证」走 <see cref="PreviewAsync"/>：不落库，只用草稿参数跑一次
/// 抽样的只读查询（行数 ≤200、超时 ≤60 秒、关跨租户），验证通过再保存。
/// 跨租户试跑单独走 <see cref="TestCrossTenantAsync"/>，权限码在控制器上单独登记。
/// </remarks>
public class SysReportDatasetService
    : BaseServiceT<SysReportDataset, SysReportDatasetSaveDto, SysReportDatasetOutDto, SysReportDatasetSearchDto>, ISysReportDatasetService
{
    /// <summary>编码/名称上限，与 BaseCode 的列宽一致</summary>
    private const int MaxCodeLength = 20;

    /// <summary>草稿预览默认行数</summary>
    private const int DefaultPreviewRows = 50;

    /// <summary>草稿预览行数上限（预览不是取数，别让人拿它当查询通道）</summary>
    private const int MaxPreviewRows = 200;

    /// <summary>草稿预览默认超时（秒）</summary>
    private const int DefaultPreviewTimeoutSeconds = 30;

    /// <summary>草稿预览超时上限（秒）</summary>
    private const int MaxPreviewTimeoutSeconds = 60;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly IReportRunner _runner;

    /// <summary>
    /// 构造函数
    /// </summary>
    public SysReportDatasetService(IReportRunner runner)
    {
        _runner = runner;
    }

    /// <summary>主数据不做组织数据范围过滤</summary>
    protected override bool IgnoreDataScope => true;

    /// <summary>
    /// 分页：支持关键字（编码 / 名称）与数据集类型筛选
    /// </summary>
    /// <remarks>
    /// 基类分页只吃 <c>queryParams</c> 里的动态列条件，而报表工作台「类型」下拉发的是
    /// <see cref="SysReportDatasetSearchDto.DatasetType"/>（搜索 DTO 自己的属性），
    /// 不在这里补 <c>WhereIF</c>，选了类型页面上不会有任何变化。
    /// 关键字同理：模糊框那条条件没有真实列名，先摘出来自己拼「编码 OR 名称」。
    /// </remarks>
    public override async Task<PagedRes<SysReportDatasetOutDto>> GetPageListAsync(SysReportDatasetSearchDto data, bool withTenant = true)
    {
        data ??= new SysReportDatasetSearchDto();

        var keyword = data.TakeKeywordParam();

        var query = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<SysReportDataset>().NotDel(), withTenant))
            .Where(data)
            .WhereIF(!string.IsNullOrWhiteSpace(keyword),
                x => (x.Code != null && x.Code.Contains(keyword!)) || (x.Name != null && x.Name.Contains(keyword!)))
            .WhereIF(data.DatasetType is not null, x => x.DatasetType == data.DatasetType);

        var result = await query
            .Select(x => new SysReportDatasetOutDto { Id = x.Id }, true)
            .ToPageListAsync(data);

        await FillAuditNamesAsync(result.Datas);
        return result;
    }

    /// <summary>
    /// 新增前：规范化、校验、软删行复活
    /// </summary>
    protected override async Task<(bool, string)> AddCheckBefore(SysReportDatasetSaveDto data)
    {
        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        var code = data.Code!;
        var alive = await Db.Queryable<SysReportDataset>()
            .NotDel()
            .Where(x => x.Code == code)
            .AnyAsync();
        if (alive)
        {
            return (false, $"数据集编码 {code} 已存在！");
        }

        // 软删的行仍占着 (code, tenantid) 唯一索引；这里把旧行原地复活，而不是让用户换个编码。
        // 必须 IgnoreAllFilters：全局软删过滤器会追加 isdeleted = false，查 x.IsDeleted 永远查不到。
        var ctxTenantId = string.IsNullOrWhiteSpace(HttpContextHelper.DataTenantId)
            ? HttpContextHelper.TenantId
            : HttpContextHelper.DataTenantId;
        var removed = await Db.Queryable<SysReportDataset>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && x.IsDeleted && x.TenantId == ctxTenantId)
            .OrderBy(x => x.Id, OrderByType.Desc)
            .FirstAsync();
        if (removed is not null)
        {
            CopyTo(removed, data);
            removed.IsDeleted = false;
            await DbNow.Updateable(removed).ExecuteCommandAsync();
            return (false, $"数据集编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// 修改前：规范化 + 编码查重（排除自身）
    /// </summary>
    protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysReportDatasetSaveDto data)
    {
        var error = Normalize(data);
        if (error.Length > 0)
        {
            return (false, error);
        }

        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return (true, string.Empty);
        }

        var currentCode = await Db.Queryable<SysReportDataset>()
            .NotDel()
            .Where(x => x.Id == data.Id)
            .Select(x => x.Code)
            .FirstAsync();
        if (string.Equals(currentCode, data.Code, StringComparison.OrdinalIgnoreCase))
        {
            return (true, string.Empty);
        }

        var duplicated = await Db.Queryable<SysReportDataset>()
            .NotDel()
            .Where(x => x.Code == data.Code)
            .AnyAsync();

        return duplicated ? (false, $"数据集编码 {data.Code} 已存在！") : (true, string.Empty);
    }

    /// <summary>
    /// 删除前：还有报表引用时不允许删
    /// </summary>
    protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return (true, string.Empty);
        }

        var used = await Db.Queryable<SysReport>()
            .NotDel()
            .Where(x => ids.Contains(x.DatasetId))
            .Select(x => x.Name)
            .Take(3)
            .ToListAsync();

        return used.Count > 0
            ? (false, $"还有报表在使用该数据集（{string.Join("、", used)}），请先调整报表的数据集。")
            : (true, string.Empty);
    }

    /// <summary>
    /// 试跑数据集（仅当前租户范围）
    /// </summary>
    public async Task<ReportRunResult> TestAsync(decimal id, ReportRunRequest request)
    {
        var dataset = await Db.Queryable<SysReportDataset>()
            .Where(x => x.Id == id)
            .FirstAsync();

        if (dataset is null)
        {
            return new ReportRunResult { Ok = false, Message = "数据集不存在，或者不属于当前租户。" };
        }

        request.DatasetId = id;
        request.TenantIds = null;
        return await _runner.ExecuteAsync(dataset, request, ReportRunContextFactory.Create());
    }

    /// <summary>
    /// 跨租户试跑（平台身份 + 单独权限码；租户身份调用会被拒绝）
    /// </summary>
    public async Task<ReportRunResult> TestCrossTenantAsync(decimal id, ReportRunRequest request)
    {
        if (!HttpContextHelper.IsPlatformUser)
        {
            return new ReportRunResult { Ok = false, Message = "只有平台管理员可以执行跨租户试跑。" };
        }

        var dataset = await Db.Queryable<SysReportDataset>()
            .Where(x => x.Id == id)
            .FirstAsync();

        if (dataset is null)
        {
            return new ReportRunResult { Ok = false, Message = "数据集不存在。" };
        }

        if (!dataset.CrossTenant)
        {
            return new ReportRunResult { Ok = false, Message = "该数据集没有开启跨租户汇总。" };
        }

        var tenantError = await ValidateTenantsAsync(request.TenantIds);
        if (tenantError is not null)
        {
            return new ReportRunResult { Ok = false, Message = tenantError };
        }

        request.DatasetId = id;
        return await _runner.ExecuteAsync(dataset, request, ReportRunContextFactory.Create(allowCrossTenant: true, request.TenantIds));
    }

    /// <summary>
    /// 草稿预览：数据集还没保存也能先验证 SQL / 接口配置，并取回样本列
    /// </summary>
    /// <remarks>
    /// 与 <see cref="TestAsync"/> 的区别：不查库、不落库，把界面上的草稿参数装成一个临时
    /// <see cref="SysReportDataset"/> 交给执行器（<c>ReportRunner</c> 本来就接受任意实体实例）。
    /// 预览固定只跑很小的行数与超时、关掉跨租户与缓存，避免它变成绕开保存的取数通道。
    /// </remarks>
    public async Task<ReportRunResult> PreviewAsync(SysReportDatasetPreviewDto? data)
    {
        data ??= new SysReportDatasetPreviewDto();

        if (data.DatasetType is < (int)ReportDatasetTypeEnum.LocalSql or > (int)ReportDatasetTypeEnum.HttpApi)
        {
            return Fail("数据集类型不支持。");
        }

        if (!string.IsNullOrWhiteSpace(data.ParamDef))
        {
            try
            {
                using var paramDoc = JsonDocument.Parse(data.ParamDef);
                if (paramDoc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return Fail("参数定义必须是 JSON 数组。");
                }
            }
            catch (JsonException ex)
            {
                return Fail("参数定义不是合法 JSON 数组：" + ex.Message);
            }
        }

        decimal? dataSourceId = null;
        string? sqlText = null;
        string? apiConfig = null;
        string? apiSecret = null;

        if (data.DatasetType == (int)ReportDatasetTypeEnum.HttpApi)
        {
            var apiError = ValidatePreviewApiConfig(data.ApiConfig);
            if (apiError is not null)
            {
                return Fail(apiError);
            }

            apiConfig = data.ApiConfig;

            var secret = data.ApiSecretInput?.Trim();
            if (!string.IsNullOrEmpty(secret))
            {
                apiSecret = DbConnectionCipher.Encrypt(secret);
            }
        }
        else
        {
            if (data.DatasetType == (int)ReportDatasetTypeEnum.ExternalSql)
            {
                if (data.DataSourceId is null or <= 0)
                {
                    return Fail("外部库数据集必须选择数据库连接。");
                }

                var connectionExists = await Db.Queryable<SysDbConnection>()
                    .NotDel()
                    .AnyAsync(x => x.Id == data.DataSourceId.Value);
                if (!connectionExists)
                {
                    return Fail("数据库连接不存在或已删除，请重新选择。");
                }

                dataSourceId = data.DataSourceId;
            }

            if (!ReportSqlGuard.Validate(data.SqlText, out var sqlError))
            {
                return Fail(sqlError);
            }

            sqlText = data.SqlText;
        }

        var rowLimit = Math.Clamp(data.RowLimit <= 0 ? DefaultPreviewRows : data.RowLimit, 1, MaxPreviewRows);
        var timeoutSeconds = Math.Clamp(
            data.TimeoutSeconds <= 0 ? DefaultPreviewTimeoutSeconds : data.TimeoutSeconds,
            1,
            MaxPreviewTimeoutSeconds);

        var dataset = new SysReportDataset
        {
            Code = "preview",
            Name = "草稿预览",
            DatasetType = data.DatasetType,
            DataSourceId = dataSourceId,
            SqlText = sqlText,
            ApiConfig = apiConfig,
            ApiSecret = apiSecret,
            ParamDef = data.ParamDef,
            RowLimit = rowLimit,
            TimeoutSeconds = timeoutSeconds,
            CrossTenant = false,
            CacheSeconds = 0,
            IsEnabled = true,
        };

        var request = new ReportRunRequest
        {
            PageIndex = 1,
            PageSize = rowLimit,
            All = false,
            Params = data.Params ?? [],
            TenantIds = null,
        };

        return await _runner.ExecuteAsync(dataset, request, ReportRunContextFactory.Create());
    }

    private static ReportRunResult Fail(string message) => new() { Ok = false, Message = message };

    /// <summary>
    /// 预览时校验 HTTP 接口配置（比保存时更严一点：url 必须是 http/https 绝对地址）
    /// </summary>
    private static string? ValidatePreviewApiConfig(string? apiConfig)
    {
        if (string.IsNullOrWhiteSpace(apiConfig))
        {
            return "HTTP 数据集必须填写接口配置。";
        }

        ReportHttpConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<ReportHttpConfig>(apiConfig, JsonOptions);
        }
        catch (JsonException ex)
        {
            return "接口配置不是合法 JSON：" + ex.Message;
        }

        if (config is null)
        {
            return "接口配置不是合法 JSON。";
        }

        if (string.IsNullOrWhiteSpace(config.Url))
        {
            return "接口配置缺少请求地址（url）。";
        }

        if (!config.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !config.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "接口地址必须以 http:// 或 https:// 开头。";
        }

        return null;
    }

    /// <summary>
    /// 校验租户范围里的租户编码都存在
    /// </summary>
    private async Task<string?> ValidateTenantsAsync(List<string>? tenantIds)
    {
        var codes = (tenantIds ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
        {
            return "跨租户报表必须选择至少一个租户。";
        }

        var known = await Db.Queryable<SysTenant>()
            .NotDel()
            .Where(x => x.Code != null && codes.Contains(x.Code))
            .Select(x => x.Code!)
            .ToListAsync();

        var missing = codes.Where(x => !known.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
        return missing.Count == 0 ? null : $"租户不存在或已删除：{string.Join("、", missing)}。";
    }

    /// <summary>
    /// 规范化：编码/名称、类型必填项、SQL 安全校验、密钥加密
    /// </summary>
    private static string Normalize(SysReportDatasetSaveDto data)
    {
        data.Code = data.Code?.Trim();
        if (string.IsNullOrWhiteSpace(data.Code))
        {
            return "数据集编码不能为空！";
        }

        if (data.Code.Length > MaxCodeLength)
        {
            return $"数据集编码不能超过 {MaxCodeLength} 个字符。";
        }

        data.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name.Trim();
        if (data.Name.Length > MaxCodeLength)
        {
            return $"数据集名称不能超过 {MaxCodeLength} 个字符。";
        }

        if (data.DatasetType is < (int)ReportDatasetTypeEnum.LocalSql or > (int)ReportDatasetTypeEnum.HttpApi)
        {
            return "数据集类型不支持。";
        }

        data.RowLimit = Math.Clamp(data.RowLimit <= 0 ? 1000 : data.RowLimit, 1, 50000);
        data.TimeoutSeconds = Math.Clamp(data.TimeoutSeconds <= 0 ? 30 : data.TimeoutSeconds, 1, 600);
        data.CacheSeconds = Math.Clamp(data.CacheSeconds, 0, 86400);
        data.Remark = data.Remark?.Trim();

        if (data.DatasetType == (int)ReportDatasetTypeEnum.HttpApi)
        {
            data.SqlText = null;
            data.DataSourceId = null;
            if (string.IsNullOrWhiteSpace(data.ApiConfig))
            {
                return "HTTP 数据集必须填写接口配置。";
            }

            if (!IsJson(data.ApiConfig, out var jsonError))
            {
                return "接口配置不是合法 JSON：" + jsonError;
            }
        }
        else
        {
            data.ApiConfig = null;
            if (data.DatasetType == (int)ReportDatasetTypeEnum.ExternalSql && data.DataSourceId is null or <= 0)
            {
                return "外部库数据集必须选择数据库连接。";
            }

            if (data.DatasetType == (int)ReportDatasetTypeEnum.LocalSql)
            {
                data.DataSourceId = null;
            }

            if (!ReportSqlGuard.Validate(data.SqlText, out var sqlError))
            {
                return sqlError;
            }

            AuditSqlChange(data.Code, data.SqlText);
        }

        if (data.CrossTenant && !HttpContextHelper.IsPlatformUser)
        {
            return "只有平台管理员可以配置跨租户数据集。";
        }

        var secretInput = data.ApiSecretInput?.Trim();
        // 留空 = 保持原密文（编辑场景）；新增时留空就是没有密钥
        data.ApiSecret = string.IsNullOrWhiteSpace(secretInput) ? null : DbConnectionCipher.Encrypt(secretInput);
        return string.Empty;
    }

    /// <summary>
    /// 数据集 SQL 变更审计（保存/改 SQL 时记一条）
    /// </summary>
    /// <remarks>
    /// 只记长度、SHA256 前 16 位、前 120 字符与操作人：既回答得了「谁在什么时候把哪条 SQL 改成了什么」，
    /// 又不会把整段 SQL 灌进日志文件。
    /// <para><b>别把 <see cref="ReportSqlGuard"/> 当成安全边界</b>：它挡的是「明显危险关键字/函数」的黑名单，
    /// 真正的边界是连库账号的权限（见《报表服务拆分说明》与部署文档：本地数据集建议用只读账号）——
    /// 审计在这里的作用是事后可追溯，不是事前拦截。</para>
    /// </remarks>
    private static void AuditSqlChange(string? code, string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return;
        }

        var text = sql.Trim();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
        var preview = text.Length <= 120 ? text : text[..120] + "…";
        LogSaveHelper.LogSysData("报表数据集 SQL 变更",
            $"数据集 {code}（{text.Length} 字符，sha256:{hash}，操作人 {HttpContextHelper.UserId}）：{preview}");
    }

    /// <summary>
    /// 是否是合法 JSON
    /// </summary>
    private static bool IsJson(string text, out string error)
    {
        error = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 把保存值写到实体上（用于软删行复活）
    /// </summary>
    private static void CopyTo(SysReportDataset row, SysReportDatasetSaveDto data)
    {
        row.Name = data.Name!;
        row.DatasetType = data.DatasetType;
        row.DataSourceId = data.DataSourceId;
        row.SqlText = data.SqlText;
        row.ApiConfig = data.ApiConfig;
        row.ParamDef = data.ParamDef;
        row.FieldDef = data.FieldDef;
        row.RowLimit = data.RowLimit;
        row.TimeoutSeconds = data.TimeoutSeconds;
        row.CrossTenant = data.CrossTenant;
        row.CacheSeconds = data.CacheSeconds;
        row.Remark = data.Remark;
        row.IsEnabled = data.IsEnabled;
        if (data.ApiSecret is not null)
        {
            row.ApiSecret = data.ApiSecret;
        }
    }
}

/// <summary>
/// 报表数据集服务接口
/// </summary>
public interface ISysReportDatasetService
    : IBaseServiceT<SysReportDataset, SysReportDatasetSaveDto, SysReportDatasetOutDto, SysReportDatasetSearchDto>
{
    /// <summary>
    /// 试跑数据集（当前租户）
    /// </summary>
    Task<ReportRunResult> TestAsync(decimal id, ReportRunRequest request);

    /// <summary>
    /// 跨租户试跑（仅平台身份）
    /// </summary>
    Task<ReportRunResult> TestCrossTenantAsync(decimal id, ReportRunRequest request);

    /// <summary>
    /// 草稿预览（数据集未保存也能先验证 SQL / 接口配置并取样本列）
    /// </summary>
    Task<ReportRunResult> PreviewAsync(SysReportDatasetPreviewDto? data);
}
