using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// API Token-输出Dto
    /// </summary>
    /// <remarks>
    /// 特意<b>不</b>继承 <c>SysApiToken</c>：令牌哈希不能出现在任何接口出参里。
    /// 字段名与实体一致，SqlSugar 的 <c>Select(x =&gt; new TOut { Id = x.Id }, true)</c> 按名自动填充。
    /// </remarks>
    public class SysApiTokenOutDto : BaseCode
    {
        /// <summary>令牌前缀（bcak_ + 前 8 位）</summary>
        public string? SecretPrefix { get; set; }

        /// <summary>接口范围（逗号分隔）</summary>
        public string? Scopes { get; set; }

        /// <summary>到期时间（空=永久）</summary>
        public DateTime? ExpireTime { get; set; }

        /// <summary>最后使用时间</summary>
        public DateTime? LastUsedTime { get; set; }

        /// <summary>成功调用次数</summary>
        public int UseCount { get; set; }

        /// <summary>允许来源 IP</summary>
        public string? AllowIps { get; set; }

        /// <summary>备注</summary>
        public string? Description { get; set; }

        /// <summary>状态文案（由服务层回填：正常 / 已停用 / 已过期）</summary>
        public string? TokenStatus { get; set; }
    }

    /// <summary>
    /// API Token-保存Dto（编辑用；不携带哈希，密钥只能通过「重新生成」拿新的明文）
    /// </summary>
    public class SysApiTokenSaveDto : BaseCode
    {
        /// <summary>
        /// 令牌明文前缀（服务端生成；<see cref="System.Text.Json.Serialization.JsonIgnoreAttribute"/> 保证客户端传不进来）
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? SecretPrefix { get; set; }

        /// <summary>
        /// 令牌明文哈希（服务端生成；客户端传不进来，编辑时保持 null 就不会覆盖旧值）
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? SecretHash { get; set; }

        /// <summary>接口范围（逗号分隔，如 SysMenu:List,File:Upload 或 SysMenu:*）</summary>
        public string? Scopes { get; set; }

        /// <summary>到期时间（空=永久）</summary>
        public DateTime? ExpireTime { get; set; }

        /// <summary>允许来源 IP（逗号分隔，支持 10.0.0.* 通配；空=不限制）</summary>
        public string? AllowIps { get; set; }

        /// <summary>备注/用途说明</summary>
        public string? Description { get; set; }
    }

    /// <summary>
    /// API Token-查询参数
    /// </summary>
    public class SysApiTokenSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// API Token-申请请求
    /// </summary>
    public class SysApiTokenCreateRequest : SysApiTokenSaveDto
    {
        // Code / Name 用基类（BaseCode）的，Scopes / ExpireTime / AllowIps / Description 用 SaveDto 的
    }

    /// <summary>
    /// API Token-申请结果（<see cref="Token"/> 只在这里出现一次，界面必须提示用户复制保存）
    /// </summary>
    public class SysApiTokenCreateResult
    {
        /// <summary>主键</summary>
        public decimal Id { get; set; }

        /// <summary>应用编码</summary>
        public string? Code { get; set; }

        /// <summary>应用名称</summary>
        public string? Name { get; set; }

        /// <summary>令牌明文（仅本次返回）</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>接口范围</summary>
        public string? Scopes { get; set; }

        /// <summary>到期时间</summary>
        public DateTime? ExpireTime { get; set; }
    }

    /// <summary>
    /// API Token-启用/停用请求（运维用：停用后令牌立刻不可用，配置与历史日志保留）
    /// </summary>
    public class SysApiTokenSetStatusRequest
    {
        /// <summary>主键</summary>
        public decimal Id { get; set; }

        /// <summary>true = 启用，false = 停用</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>
    /// 可授权的接口项（供界面勾选）
    /// </summary>
    public class SysApiScopeItem
    {
        /// <summary>授权值，如 <c>SysMenu:List</c> / <c>SysMenu:*</c></summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>显示名，如 <c>菜单管理 · 查询</c></summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>分组（控制器显示名）</summary>
        public string Group { get; set; } = string.Empty;
    }

    /// <summary>
    /// API Token 鉴权结果（鉴权链内部使用，不对外暴露）
    /// </summary>
    public class SysApiTokenAuthInfo
    {
        /// <summary>令牌主键</summary>
        public decimal TokenId { get; set; }

        /// <summary>应用编码</summary>
        public string? Code { get; set; }

        /// <summary>接口范围原始串</summary>
        public string? Scopes { get; set; }

        /// <summary>令牌名称（写进接口访问日志的「令牌名称」列，令牌后来改名不影响历史日志）</summary>
        public string? Name { get; set; }

        /// <summary>允许来源 IP</summary>
        public string? AllowIps { get; set; }

        /// <summary>令牌所属租户</summary>
        public string? TenantId { get; set; }

        /// <summary>创建人（作为调用身份）</summary>
        public decimal CreatedId { get; set; }
    }
}
