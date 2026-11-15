using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 管理端操作日志。
    /// 平台管理端与租户管理端的重要写操作（新增 / 修改 / 删除 / 状态变更 / 初始化 / 导入导出等）都记录在此，
    /// 供「平台操作日志」「操作日志」两页按平台 / 租户维度分别查询。
    /// </summary>
    [SugarTable("SYS_OPERATION_LOG", IsCreateTableFiledSort = true)]
    public class SysOperationLog : BaseEntity
    {
        /// <summary>
        /// 操作时间（业务时间；公共审计列 createdTime 在通用网格里默认不显示）
        /// </summary>
        [SugarColumn(ColumnDescription = "操作时间", IsNullable = true)]
        public DateTime? OperatedTime { get; set; }

        /// <summary>
        /// 是否平台操作（true=平台管理端；false=租户管理端）
        /// </summary>
        [SugarColumn(ColumnDescription = "是否平台操作", IsNullable = false)]
        public bool IsPlatform { get; set; }

        /// <summary>
        /// 模块（如「租户管理」「用户管理」）
        /// </summary>
        [SugarColumn(ColumnDescription = "模块", Length = 100, IsNullable = true)]
        public string? Module { get; set; }

        /// <summary>
        /// 业务模块（操作是从哪个菜单页面发起的，如「用户管理」）
        /// </summary>
        /// <remarks>
        /// 前端随每个请求回传「当前菜单里配置的名称」（请求头 <c>X-Op-BizModule</c>，见 UiApiClient）。
        /// 服务端只能按控制器名推 <see cref="Module"/>，像垃圾站（UiRecycle）这种被几十个页面共用的接口，
        /// 光看模块名看不出是哪个业务页面做的高危操作，所以单独留一列。
        /// </remarks>
        [SugarColumn(ColumnDescription = "业务模块", Length = 100, IsNullable = true)]
        public string? BizModule { get; set; }

        /// <summary>
        /// 接口控制器（如 PlatTenant）
        /// </summary>
        [SugarColumn(ColumnDescription = "接口控制器", Length = 100, IsNullable = true)]
        public string? Controller { get; set; }

        /// <summary>
        /// 动作（接口方法名，如 SetStatus）
        /// </summary>
        [SugarColumn(ColumnDescription = "动作", Length = 50, IsNullable = true)]
        public string? Action { get; set; }

        /// <summary>
        /// 动作名称（如「状态变更」）
        /// </summary>
        [SugarColumn(ColumnDescription = "动作名称", Length = 50, IsNullable = true)]
        public string? ActionName { get; set; }

        /// <summary>
        /// 接口路径
        /// </summary>
        [SugarColumn(ColumnDescription = "接口路径", Length = 300, IsNullable = true)]
        public string? ApiPath { get; set; }

        /// <summary>
        /// 请求方法
        /// </summary>
        [SugarColumn(ColumnDescription = "请求方法", Length = 10, IsNullable = true)]
        public string? HttpMethod { get; set; }

        /// <summary>
        /// 目标记录主键（单个 id 或逗号分隔的 ids）
        /// </summary>
        [SugarColumn(ColumnDescription = "目标记录主键", Length = 200, IsNullable = true)]
        public string? TargetId { get; set; }

        /// <summary>
        /// 操作人账号
        /// </summary>
        [SugarColumn(ColumnDescription = "操作人账号", Length = 100, IsNullable = true)]
        public string? OperatorCode { get; set; }

        /// <summary>
        /// 操作人名称
        /// </summary>
        [SugarColumn(ColumnDescription = "操作人名称", Length = 100, IsNullable = true)]
        public string? OperatorName { get; set; }

        /// <summary>
        /// 客户端 IP
        /// </summary>
        [SugarColumn(ColumnDescription = "客户端 IP", Length = 64, IsNullable = true)]
        public string? ClientIp { get; set; }

        /// <summary>
        /// 是否成功
        /// </summary>
        [SugarColumn(ColumnDescription = "是否成功", IsNullable = false)]
        public bool IsSuccess { get; set; }

        /// <summary>
        /// 响应状态码
        /// </summary>
        [SugarColumn(ColumnDescription = "响应状态码", IsNullable = false)]
        public int StatusCode { get; set; }

        /// <summary>
        /// 耗时（毫秒）
        /// </summary>
        [SugarColumn(ColumnDescription = "耗时（毫秒）", IsNullable = false)]
        public long DurationMs { get; set; }

        /// <summary>
        /// 失败原因 / 业务返回消息
        /// </summary>
        [SugarColumn(ColumnDescription = "失败原因", Length = 500, IsNullable = true)]
        public string? ErrorMessage { get; set; }

        /// <summary>
        /// 请求参数摘要（脱敏后截断）
        /// </summary>
        [SugarColumn(ColumnDescription = "请求参数摘要", Length = 500, IsNullable = true)]
        public string? RequestSummary { get; set; }
    }
}
