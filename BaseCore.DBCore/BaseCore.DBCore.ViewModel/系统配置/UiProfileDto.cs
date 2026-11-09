using System.Collections.Generic;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 后台界面品牌/运行信息（登录前也要能取到，接口匿名）
    /// </summary>
    /// <remarks>
    /// 故意不叫 *OutDto：它不是实体派生类型，SelfTest 的“OutDto 必须继承同名实体”约定不适用。
    /// </remarks>
    public class UiProfileOut
    {
        /// <summary>
        /// 是否启用内置后台界面（false 时下游可完全不暴露 /admin）
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 界面标题
        /// </summary>
        public string Title { get; set; } = "BaseCore 管理后台";

        /// <summary>
        /// Logo 地址（可为空，前端退回文字标题）
        /// </summary>
        public string? Logo { get; set; }

        /// <summary>
        /// 页脚文案
        /// </summary>
        public string? Footer { get; set; }

        /// <summary>
        /// 主色（Bootstrap 变量值，如 #0d6efd）
        /// </summary>
        public string PrimaryColor { get; set; } = "#0d6efd";

        /// <summary>
        /// 界面路由前缀（默认 /admin）
        /// </summary>
        public string RoutePrefix { get; set; } = "/admin";

        /// <summary>
        /// 是否允许在租户账号下切换身份（多租户场景）
        /// </summary>
        public bool AllowTenantSwitch { get; set; } = true;

        /// <summary>
        /// 框架程序集版本（取自 BaseCore.DBCore.ViewModel 的程序集版本）
        /// </summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>
        /// 本次返回的品牌是否来自“租户配置”（false 表示平台配置或 appsettings 默认值）
        /// </summary>
        public bool FromTenant { get; set; }

        /// <summary>
        /// 生效的租户编码（FromTenant = true 时有值）
        /// </summary>
        public string? TenantCode { get; set; }
    }

    /// <summary>
    /// 界面品牌读取请求
    /// </summary>
    /// <remarks>
    /// 登录页要在“用户还没登录”时就按租户显示品牌，所以允许显式传租户编码；
    /// 传空则按当前登录身份自动判定（租户用户取本租户，平台/匿名取平台配置）。
    /// </remarks>
    public class UiProfileIn
    {
        /// <summary>
        /// 租户编码（登录页租户下拉的选中值）
        /// </summary>
        public string? TenantId { get; set; }
    }
}
