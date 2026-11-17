using BaseCore.DBCore.Model.Base;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 报表/看板分享链接：一个报表一条记录，令牌生成后就固定下来（不再每次点「分享」都换地址）
    /// </summary>
    /// <remarks>
    /// <para>为什么要单独的表、而不是在 <c>SYS_REPORT</c> 上加一列：分享是「不登录也能看」的凭据，
    /// 它要有自己的启停、访问计数与重置动作；放进报表表会让「编辑报表」的通用保存接口顺手能改掉令牌。</para>
    /// <para><see cref="Token"/> 是随机的 url-safe 串（<c>/s/{token}</c>），<b>不受登录态与权限码约束</b>：
    /// 拿到链接的人可以匿名打开这个大屏页。所以：令牌只能由「分享」入口显式生成/重置，
    /// 报表改编码、改名称都不会让它失效（链接是「固定的」），要失效只能停用或重置。</para>
    /// <para>匿名取数走 <c>ReportShare</c> 接口：令牌只解析出报表 Id，不接受前端传报表编码/Id；
    /// 租户由本行 <see cref="BaseEntity.TenantId"/> 决定，查询时显式带租户条件
    /// （匿名请求没有租户 claim，<c>WithTenant()</c> 此时不拼条件，直接依赖它等于不过滤）。</para>
    /// </remarks>
    [SugarTable("SYS_REPORT_SHARE", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Report", nameof(TenantId), OrderByType.Desc, nameof(ReportId), OrderByType.Desc, isUnique: true)]
    [SugarIndex("index_{table}_Token", nameof(Token), OrderByType.Desc, isUnique: true)]
    public class SysReportShare : BaseModel
    {
        /// <summary>
        /// 报表 Id（<c>SYS_REPORT</c>）；「一个报表一条分享记录」由唯一索引保证
        /// </summary>
        [SugarColumn(ColumnDescription = "报表Id", IsNullable = false)]
        public decimal ReportId { get; set; }

        /// <summary>
        /// 分享令牌（url-safe，<c>/s/{token}</c>）；全局唯一，重置 = 换一个新的
        /// </summary>
        [SugarColumn(ColumnDescription = "分享令牌", IsNullable = false, Length = 64)]
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// 访问次数（匿名打开一次大屏页 +1，只做用量参考，不参与限流）
        /// </summary>
        [SugarColumn(ColumnDescription = "访问次数", IsNullable = false, DefaultValue = "0")]
        public int AccessCount { get; set; }

        /// <summary>
        /// 最近访问时间
        /// </summary>
        [SugarColumn(ColumnDescription = "最近访问时间", IsNullable = true)]
        public DateTime? LastAccessTime { get; set; }

        /// <summary>
        /// 备注（谁发给谁、用在哪块屏幕之类）
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }

        /// <summary>
        /// 过期时间（<c>null</c> = 永不过期）；到点后 <c>/s/{token}</c> 提示「分享链接已过期」
        /// </summary>
        /// <remarks>
        /// <para>为什么一定要有过期时间：分享链接是「拿到就能看」的匿名凭据，发出去之后没有任何自动回收机制
        /// （对方会转发、会贴进群里、会印在墙上）。停用与重置都是**人工**动作，管理员忘了收，
        /// 这条链接就永久有效。默认 30 天到期，让「忘了收回」的链接自己失效。</para>
        /// <para><c>null</c> 只给「确实要长期挂在电视上」的场景用，由管理员显式选择；老数据迁移上来是 <c>null</c>
        /// （历史行为），新建的一律带默认过期时间。</para>
        /// </remarks>
        [SugarColumn(ColumnDescription = "过期时间", IsNullable = true)]
        public DateTime? ExpiresTime { get; set; }
    }
}
