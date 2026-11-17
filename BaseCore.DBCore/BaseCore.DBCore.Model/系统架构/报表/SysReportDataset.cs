using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 报表数据集：报表取数的唯一入口（本地库 SQL / 外部库 SQL / HTTP API）
    /// </summary>
    /// <remarks>
    /// <para>一个数据集 = 一条取数定义，报表只引用它，不重复写 SQL。三种来源共用一个表：</para>
    /// <list type="bullet">
    /// <item><c>DatasetType = 0</c>：本地库 SQL（走当前租户库，全局租户过滤器之外由 SQL 自己兜住租户条件）；</item>
    /// <item><c>DatasetType = 1</c>：外部库 SQL（<see cref="DataSourceId"/> 指向 <c>SYS_DB_CONNECTION</c>）；</item>
    /// <item><c>DatasetType = 2</c>：HTTP API（<see cref="ApiConfig"/> 是 JSON 配置，认证凭据单独加密存 <see cref="ApiSecret"/>）。</item>
    /// </list>
    /// <para>SQL 只允许单条只读查询，写操作/多语句/注释由 <c>ReportSqlGuard</c> 在服务端拦掉，不依赖前端校验。</para>
    /// <para><see cref="ParamDef"/> / <see cref="FieldDef"/> 都是 JSON 字符串，前者描述运行参数（名称/类型/必填/默认值），
    /// 后者描述结果字段（显示名/格式/是否汇总），报表层可直接复用或覆盖。</para>
    /// </remarks>
    [SugarTable("SYS_REPORT_DATASET", IsCreateTableFiledSort = true)]
    public class SysReportDataset : BaseCode
    {
        /// <summary>
        /// 数据集类型（0 本地库 SQL / 1 外部库 SQL / 2 HTTP API），见 <see cref="ReportDatasetTypeEnum"/>
        /// </summary>
        [SugarColumn(ColumnDescription = "数据集类型", IsNullable = false, DefaultValue = "0")]
        public int DatasetType { get; set; }

        /// <summary>
        /// 外部数据库连接 Id：<see cref="DatasetType"/> = 1 时必填，指向 <c>SYS_DB_CONNECTION</c>
        /// </summary>
        [SugarColumn(ColumnDescription = "外部数据库连接Id", IsNullable = true)]
        public decimal? DataSourceId { get; set; }

        /// <summary>
        /// SQL 语句（<see cref="DatasetType"/> = 0/1 时使用；只允许单条 SELECT/WITH）
        /// </summary>
        /// <remarks>
        /// 参数一律用 SqlSugar 的 <c>@参数名</c> 绑定（服务端转成 SugarParameter），不要拼接字符串；
        /// 系统参数由服务端注入：<c>@tenantId</c>、<c>@tenantCode</c>、<c>@userId</c>、<c>@account</c>、<c>@now</c>。
        /// </remarks>
        [SugarColumn(ColumnDescription = "SQL语句", ColumnDataType = "text", IsNullable = true)]
        public string? SqlText { get; set; }

        /// <summary>
        /// HTTP 配置（JSON）：url / method / headers / body / authType / authHeaderName / dataPath / fieldMap / timeoutSeconds
        /// </summary>
        /// <remarks>
        /// 配置里<b>不存明文凭据</b>：认证密钥加密后放 <see cref="ApiSecret"/>，读取时永不回传前端。
        /// </remarks>
        [SugarColumn(ColumnDescription = "HTTP配置", ColumnDataType = "text", IsNullable = true)]
        public string? ApiConfig { get; set; }

        /// <summary>
        /// HTTP 认证密钥（AES 密文，<b>永不回传前端</b>；编辑时留空表示不修改）
        /// </summary>
        [SugarColumn(ColumnDescription = "认证密钥(密文)", IsNullable = true, Length = 1000)]
        [JsonIgnore]
        public string? ApiSecret { get; set; }

        /// <summary>
        /// 参数定义（JSON 数组：name / label / type / required / defaultValue / options）
        /// </summary>
        [SugarColumn(ColumnDescription = "参数定义", ColumnDataType = "text", IsNullable = true)]
        public string? ParamDef { get; set; }

        /// <summary>
        /// 字段定义（JSON 数组：field / label / format / align / summary）
        /// </summary>
        [SugarColumn(ColumnDescription = "字段定义", ColumnDataType = "text", IsNullable = true)]
        public string? FieldDef { get; set; }

        /// <summary>
        /// 最大返回行数（超过即截断，服务端强制；默认 1000，硬上限 50000）
        /// </summary>
        [SugarColumn(ColumnDescription = "最大行数", IsNullable = false, DefaultValue = "1000")]
        public int RowLimit { get; set; } = 1000;

        /// <summary>
        /// 执行超时（秒，默认 30，范围 1–600）
        /// </summary>
        [SugarColumn(ColumnDescription = "超时秒数", IsNullable = false, DefaultValue = "30")]
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>
        /// 是否允许跨租户取数：只有平台身份 + <c>plat_report:cross_tenant</c> 权限才能使用
        /// </summary>
        /// <remarks>
        /// 打开后 SQL 不再由框架强制注入租户条件，运行时必须显式选择租户范围，结果必须带租户列并记审计日志。
        /// </remarks>
        [SugarColumn(ColumnDescription = "允许跨租户", IsNullable = false)]
        public bool CrossTenant { get; set; }

        /// <summary>
        /// 结果缓存秒数（0 = 不缓存；上限 3600）
        /// </summary>
        [SugarColumn(ColumnDescription = "缓存秒数", IsNullable = false, DefaultValue = "0")]
        public int CacheSeconds { get; set; }

        /// <summary>
        /// 备注（说明数据口径，便于交接）
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 500)]
        public string? Remark { get; set; }
    }
}
