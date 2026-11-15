using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 外部接口访问授权表（API Token / API Key）
    /// </summary>
    /// <remarks>
    /// 参照「AI 服务的 API Key」模式：后台申请一次，明文只展示一次，之后库里只留哈希。
    /// 外部系统用请求头 <c>X-Api-Token</c>（或 <c>Authorization: Bearer &lt;token&gt;</c>）调用本系统接口，
    /// 鉴权在 <c>JwtHandler</c> 里先于 JWT 校验：命中则按 <see cref="Scopes"/> 判定这一次请求的
    /// 控制器/动作是否在授权范围内，再以「令牌所属租户 + <b>运行账号</b>」的身份继续执行。
    /// <para>
    /// 运行账号（<see cref="UserId"/>）是「这条令牌代表谁写数据」：业务表的 <c>CREATEDID/UPDATEDID</c>、
    /// 操作日志的操作人、数据范围（仅本人）都按它算。留空才回落到历史行为——用签发人（<c>CreatedId</c>）冒充。
    /// 两者必须区分：<c>CreatedId</c> 是「谁申请/签发了令牌」，运行账号是「令牌以谁的身份调用」。
    /// </para>
    /// <list type="bullet">
    /// <item>Token 明文形如 <c>bcak_xxxxxxxxxxxx</c>，库里只存 SHA-256 哈希与可读前缀；</item>
    /// <item>过期时间留空 = 永久有效；<c>IsEnabled=false</c> = 立即停用；</item>
    /// <item>删除 = 逻辑删除，停用/删除都会让已在用的 Token 立刻失效（校验时查库，不做长期缓存）。</item>
    /// </list>
    /// </remarks>
    [SugarTable("SYS_API_TOKEN", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_SecretHash", nameof(SysApiToken.SecretHash), OrderByType.Asc, true)]
    public class SysApiToken : BaseCode
    {
        /// <summary>
        /// 令牌明文前缀（bcak_ + 前 8 位），用于列表辨认，本身不可用于鉴权
        /// </summary>
        [SugarColumn(ColumnDescription = "令牌前缀", IsNullable = false, Length = 32)]
        public string SecretPrefix { get; set; } = string.Empty;

        /// <summary>
        /// 令牌明文的 SHA-256（十六进制小写），鉴权时用它等值查询
        /// </summary>
        [SugarColumn(ColumnDescription = "令牌哈希", IsNullable = false, Length = 64)]
        public string SecretHash { get; set; } = string.Empty;

        /// <summary>
        /// 可访问的接口范围，逗号分隔。支持三种写法：
        /// <c>SysMenu:List</c>（精确到动作）、<c>SysMenu:*</c>（整个控制器）、<c>*</c>（全部）。
        /// 留空 = 不允许访问任何接口（必须显式授权，避免“申请了就全通”）。
        /// </summary>
        [SugarColumn(ColumnDescription = "接口范围", IsNullable = true, Length = 2000)]
        public string? Scopes { get; set; }

        /// <summary>
        /// 到期时间（为空=永久有效）
        /// </summary>
        [SugarColumn(ColumnDescription = "到期时间", IsNullable = true)]
        public DateTime? ExpireTime { get; set; }

        /// <summary>
        /// 最后一次成功使用时间
        /// </summary>
        [SugarColumn(ColumnDescription = "最后使用时间", IsNullable = true)]
        public DateTime? LastUsedTime { get; set; }

        /// <summary>
        /// 成功调用次数
        /// </summary>
        [SugarColumn(ColumnDescription = "调用次数", IsNullable = false)]
        public int UseCount { get; set; }

        /// <summary>
        /// 允许的来源 IP（逗号分隔，支持 10.0.0.* 通配；留空=不限制）
        /// </summary>
        [SugarColumn(ColumnDescription = "允许来源IP", IsNullable = true, Length = 500)]
        public string? AllowIps { get; set; }

        /// <summary>
        /// 运行账号（SYS_USER.ID）：令牌调用接口时以这个用户身份执行（审计字段、数据范围、操作日志都用它）。
        /// </summary>
        /// <remarks>
        /// 留空 = 沿用历史行为，用签发人（<c>CreatedId</c>）当调用身份。
        /// 建议给令牌单独建「服务账号」（<see cref="SysUserTypeEnum.Service"/>）后再绑定，
        /// 这样业务表里看到的是「ERP 服务账号」而不是某个员工的账号。
        /// </remarks>
        [SugarColumn(ColumnDescription = "运行账号", IsNullable = true)]
        public decimal? UserId { get; set; }

        /// <summary>
        /// 备注/用途说明
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Description { get; set; }
    }
}
