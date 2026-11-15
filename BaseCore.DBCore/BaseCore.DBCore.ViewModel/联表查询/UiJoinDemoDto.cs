namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 联表查询演示：查询条件沿用 BaseSearch（前端网格按 queryParams.filedParams 传条件）。
    /// </summary>
    public class UiJoinDemoSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// 联表查询演示：用户 + 租户名称 + 组织名称。
    /// </summary>
    /// <remarks>
    /// 这个 DTO 的字段就是「接口返回的联表字段」：tenantName / orgName 并不在 SysUser 表里，
    /// 由 <c>SYS_USER LEFT JOIN SYS_TENANT / SYS_ORG</c> 带出来。后台 <c>EntityCrud</c> 的
    /// <c>JoinFields</c> 参数声明这些字段后，列设置里就能勾选/改名/调宽，与实体列完全一样。
    /// </remarks>
    public class UiJoinDemoRowDto
    {
        /// <summary>主键（网格行操作/选中用）</summary>
        public decimal Id { get; set; }

        /// <summary>用户编码（实体列）</summary>
        public string? UserCode { get; set; }

        /// <summary>用户名（实体列）</summary>
        public string? UserName { get; set; }

        /// <summary>昵称（实体列）</summary>
        public string? NickName { get; set; }

        /// <summary>租户编码（实体列）</summary>
        public string? TenantId { get; set; }

        /// <summary>租户名称（联表字段：SYS_TENANT.NAME）</summary>
        public string? TenantName { get; set; }

        /// <summary>组织名称（联表字段：SYS_ORG.NAME）</summary>
        public string? OrgName { get; set; }

        /// <summary>状态（实体列）</summary>
        public SysUserEnum Status { get; set; }

        /// <summary>创建时间（实体列）</summary>
        public DateTime? CreatedTime { get; set; }
    }
}
