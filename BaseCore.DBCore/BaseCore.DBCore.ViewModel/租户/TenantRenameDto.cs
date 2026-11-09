namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 租户改名入参：只有名称可改。
    /// </summary>
    /// <remarks>
    /// 租户编码刻意不在入参里——编码被菜单权限、租户管理员账号、基础数据初始化等按 Code 绑定，
    /// 改了编码等于把租户“换了个身份”，所以列表上的「修改」只允许改名称，编号只读展示。
    /// </remarks>
    public class TenantRenameDto
    {
        /// <summary>租户主键</summary>
        public decimal Id { get; set; }

        /// <summary>新的租户名称（必填，最长 20 个字符，与 SYS_TENANT.NAME 列长度一致）</summary>
        public string? Name { get; set; }
    }
}
