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

        /// <summary>运行账号主键（SYS_USER.ID；空=沿用签发人）</summary>
        public decimal? UserId { get; set; }

        /// <summary>运行账号的登录账号（服务层按 UserId 回填，界面编辑时用它提交）</summary>
        public string? RunUserCode { get; set; }

        /// <summary>运行账号的显示名（服务层回填昵称，列表展示用）</summary>
        public string? RunUserName { get; set; }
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

        /// <summary>
        /// 运行账号的登录账号（SYS_USER.USERCODE）：填了就代表「这条令牌以该用户身份调用」，
        /// 留空/不传 = 沿用签发人；传空串 = 解绑，回到沿用签发人。服务端在这里把它解析成 <see cref="UserId"/>。
        /// </summary>
        public string? RunUserCode { get; set; }

        /// <summary>
        /// 运行账号主键（服务端由 <see cref="RunUserCode"/> 解析后写入，客户端传不进来，
        /// 避免绕过「账号必须存在且属于本租户/平台」的校验直接塞 Id）
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public decimal? UserId { get; set; }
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
    /// API Token-可绑定的运行账号（下拉候选项）
    /// </summary>
    /// <remarks>
    /// 只回账号与显示名：运行账号的选择范围由服务端按令牌所属作用域决定
    /// （平台令牌只能绑平台用户，租户令牌只能绑本租户用户），界面不需要自己过滤。
    /// </remarks>
    public class SysApiTokenUserOptionDto
    {
        /// <summary>用户主键</summary>
        public decimal Id { get; set; }

        /// <summary>登录账号（<c>SYS_USER.USERNAME</c>），提交时用它</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>显示名（昵称优先，没有昵称回落账号）</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>用户类型（0 租户用户 / 1 平台管理员 / 2 超级管理员 / 3 服务账号）</summary>
        public int UserType { get; set; }
    }

    /// <summary>
    /// API Token-绑定/解绑运行账号请求（列表操作列的「运行账号」按钮）
    /// </summary>
    public class SysApiTokenSetRunUserRequest
    {
        /// <summary>令牌主键</summary>
        public decimal Id { get; set; }

        /// <summary>运行账号的登录账号；空/不传 = 解绑，回到「沿用签发人」</summary>
        public string? RunUserCode { get; set; }
    }

    /// <summary>
    /// 可授权的接口项（服务内部用的扁平清单；界面按 <see cref="SysApiScopeGroupDto"/> 的两层树展示）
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
    /// 接口令牌「授权范围」选择器的第一层：菜单页签（没有对应菜单页签的接口按控制器归组）
    /// </summary>
    /// <remarks>
    /// 层级刻意只有两层：**菜单页签 → 按钮**。控制器是代码里的实现细节，菜单上并没有这一层，
    /// 多插一层只会让人多读一行、还容易被误当成菜单结构（这是第一版被用户指出的问题）。
    /// 有多个动作共用同一权限码时（如查询与 <c>Tenants</c> 都走 <c>:list</c>），合并成同一个按钮行，
    /// 勾选它就把这几个接口一起授权。
    /// </remarks>
    public class SysApiScopeGroupDto
    {
        /// <summary>页签编码（菜单 <c>Code</c>）；无菜单页签时是 <c>ctrl:控制器名</c></summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>页签名称（菜单 <c>Name</c>）；无菜单页签时是控制器显示名</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>是否来自菜单页签（false = 菜单里没有承载，只是接口分组）</summary>
        public bool FromMenu { get; set; }

        /// <summary>这一层勾选时全选/取消的子项（每个子项 = 菜单里的一个按钮）</summary>
        public List<SysApiScopeActionDto> Actions { get; set; } = new();
    }

    /// <summary>
    /// 第二层：按钮（一行 = 菜单里的一个按钮；没有菜单按钮的动作按「一个接口一行」落在控制器组里）
    /// </summary>
    public class SysApiScopeActionDto
    {
        /// <summary>授权值，如 <c>ApiAccessLog:List</c>（写进令牌 <c>Scopes</c>）；多值时为第一个值</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>这一行覆盖的<b>全部</b>授权值（同一权限码下有多个动作时有两个以上）</summary>
        public List<string> Values { get; set; } = new();

        /// <summary>动作名，如 <c>List</c>；多值时为第一个动作名</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>按钮名称（菜单里那行按钮的 <c>Name</c>，如「查询」）；没挂菜单按钮时回落动作名</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>鉴权时校验的权限码，如 <c>api_access_log:list</c></summary>
        public string? PermissionCode { get; set; }

        /// <summary>菜单里有没有对应按钮（false = 菜单未承载，页面不会有入口）</summary>
        public bool HasMenuButton { get; set; }

        /// <summary>特殊范围（如定时任务 <c>job:*</c>）——不对应任何菜单按钮，但也不是「漏挂按钮」</summary>
        public bool IsSpecialScope { get; set; }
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

        /// <summary>
        /// 运行账号（SYS_USER.ID）：令牌调用时以它作为 <c>ClaimTypes.NameIdentifier</c>，
        /// 业务表的创建人/修改人、数据范围、操作日志操作人都落在这个账号上。
        /// 为 0 时回落到 <see cref="CreatedId"/>（历史行为：用签发人当身份）。
        /// </summary>
        public decimal UserId { get; set; }

        /// <summary>签发人（创建人）：令牌是谁申请出来的，仅作审计追溯</summary>
        public decimal CreatedId { get; set; }
    }
}
