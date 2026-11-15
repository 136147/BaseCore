namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 「归属租户」下拉项（平台页共享）。
    /// </summary>
    /// <remarks>
    /// 平台页会把「平台内置」和「各租户」的数据放在同一张列表里，只显示编码分不清是谁的，
    /// 所以列表要多一列「归属」+ 同名查询下拉，候选就来自这个 DTO。
    /// 生成入口统一走 <c>TenantScopeLabels.OptionsAsync</c>，不要再各页自己查 SYS_TENANT。
    /// </remarks>
    public class TenantOptionDto
    {
        /// <summary>租户编码；平台项固定为 PLATFORM</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>界面显示名；平台项为「平台」</summary>
        public string? Name { get; set; }

        /// <summary>是否平台内置（界面用它把平台项排在最前面）</summary>
        public bool IsPlatform { get; set; }
    }
}
