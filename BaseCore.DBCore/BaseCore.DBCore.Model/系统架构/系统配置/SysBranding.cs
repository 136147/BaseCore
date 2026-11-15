using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 界面品牌配置（平台一套、每个租户各一套）
    /// </summary>
    /// <remarks>
    /// 早期版本把品牌拆成 SYS_PLAT_CONFIG / SYS_CONFIG 里的 ui.title、ui.logo… 四行键值对，
    /// 平台配置页与系统配置页混在一起、改一个品牌要写四行，租户侧还占用系统配置的编码空间。
    /// 这里改成一张独立的表：一行就是一套完整的品牌，用 Scope + TenantId 区分平台与租户。
    /// </remarks>
    [SugarTable("SYS_BRANDING", IsCreateTableFiledSort = true)]
    public class SysBranding : BaseEntity
    {
        /// <summary>
        /// 作用范围（0=平台，1=租户）
        /// </summary>
        [SugarColumn(ColumnDescription = "作用范围（0=平台，1=租户）", IsNullable = false)]
        public int Scope { get; set; } = BrandingScope.Platform;

        /// <summary>
        /// 界面名称（浏览器标题、侧栏品牌文字、登录页标题）
        /// </summary>
        [SugarColumn(ColumnDescription = "界面名称", IsNullable = false, Length = 100)]
        public string? Title { get; set; } = string.Empty;

        /// <summary>
        /// Logo 图片地址（空则用名称前两个字的方块标记）
        /// </summary>
        [SugarColumn(ColumnDescription = "Logo 地址", IsNullable = true, Length = 500)]
        public string? Logo { get; set; } = string.Empty;

        /// <summary>
        /// 页脚文字
        /// </summary>
        [SugarColumn(ColumnDescription = "页脚文字", IsNullable = true, Length = 200)]
        public string? Footer { get; set; } = string.Empty;

        /// <summary>
        /// 主色（如 #0d6efd），预留给主题色使用
        /// </summary>
        [SugarColumn(ColumnDescription = "主色", IsNullable = true, Length = 50)]
        public string? PrimaryColor { get; set; } = string.Empty;

        /// <summary>
        /// 默认打开显示菜单页签（菜单的 Path，如 /sys/user；空 = 首页）
        /// </summary>
        /// <remarks>
        /// 登录成功后按这个路径落地（平台身份读平台行，租户身份读自己租户的行）；
        /// 路径不在该账号的导航树里时自动退回首页，避免把没有权限的人送到 403。
        /// </remarks>
        [SugarColumn(ColumnDescription = "默认打开菜单页签", IsNullable = true, Length = 300)]
        public string? HomePath { get; set; }
    }

    /// <summary>
    /// 品牌配置的作用范围
    /// </summary>
    public static class BrandingScope
    {
        /// <summary>
        /// 平台（TenantId 固定写 PLATFORM）
        /// </summary>
        public const int Platform = 0;

        /// <summary>
        /// 租户（TenantId 写租户编码）
        /// </summary>
        public const int Tenant = 1;

        /// <summary>
        /// 平台行使用的租户编码
        /// </summary>
        public const string PlatformTenantCode = "PLATFORM";
    }
}
