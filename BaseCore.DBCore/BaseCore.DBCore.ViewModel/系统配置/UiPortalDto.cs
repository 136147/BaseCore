using System.Collections.Generic;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 登录页租户下拉项（只暴露编码与名称）
    /// </summary>
    public class UiTenantOption
    {
        /// <summary>
        /// 租户编码
        /// </summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>
        /// 租户名称
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// 实体元数据请求（按实体类型名取字段元数据）
    /// </summary>
    public class UiFieldRequest
    {
        /// <summary>
        /// 实体类型名（如 SysUser），在 BaseCore.DBCore.Model 程序集里按名字查找
        /// </summary>
        public string Entity { get; set; } = string.Empty;
    }

    /// <summary>
    /// 实体字段元数据：枚举给选项、bool 给开关、非空给必填、SugarColumn.Length 给长度上限
    /// </summary>
    public class UiFieldMeta
    {
        /// <summary>
        /// 属性名（camelCase 由前端转换）
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 列标题（优先取 SugarColumn.ColumnDescription）
        /// </summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// 控件类型：text / number / date / select / switch / password
        /// </summary>
        public string Kind { get; set; } = "text";

        /// <summary>
        /// 是否必填（数据库非空）
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// 最大长度（字符串列，来自 SugarColumn.Length，0 表示未声明）
        /// </summary>
        public int MaxLength { get; set; }

        /// <summary>
        /// 下拉选项（枚举类型才有）
        /// </summary>
        public List<UiFieldOption> Options { get; set; } = new();
    }

    /// <summary>
    /// 下拉选项
    /// </summary>
    public class UiFieldOption
    {
        /// <summary>
        /// 值
        /// </summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>
        /// 显示文本
        /// </summary>
        public string Text { get; set; } = string.Empty;
    }

    /// <summary>
    /// 表格偏好查询请求
    /// </summary>
    public class UiGridPrefRequest
    {
        /// <summary>
        /// 页面标识（控制器名）
        /// </summary>
        public string PageKey { get; set; } = string.Empty;
    }

    /// <summary>
    /// 表格偏好保存请求
    /// </summary>
    public class UiGridPrefSave
    {
        /// <summary>
        /// 页面标识（控制器名）
        /// </summary>
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 列配置 JSON
        /// </summary>
        public string? ColumnsJson { get; set; }

        /// <summary>
        /// 默认排序字段
        /// </summary>
        public string? SortField { get; set; }

        /// <summary>
        /// 默认是否降序
        /// </summary>
        public bool SortDesc { get; set; }

        /// <summary>
        /// 每页条数（10/15/30/100/200，0 表示不设置）
        /// </summary>
        public int PageSize { get; set; }

        /// <summary>
        /// 是否显示表头下的「查询行」（null 表示没设过，按默认显示处理）
        /// </summary>
        public bool? ShowFilterRow { get; set; }
    }

    /// <summary>
    /// 快捷查询配置请求（网格上方那组「查询设置」控件）
    /// </summary>
    /// <remarks>
    /// 与 UiGridPref* 分开：列设置管表格本身（列顺序/显隐/列宽/搜索行），
    /// 查询设置管网格上方那组快捷查询控件，两者存不同的表。
    /// </remarks>
    public class UiQueryPrefRequest
    {
        /// <summary>
        /// 页面标识（如 UiOnlineUser）
        /// </summary>
        public string? PageKey { get; set; }
    }

    /// <summary>
    /// 快捷查询配置保存
    /// </summary>
    public class UiQueryPrefSave
    {
        /// <summary>
        /// 页面标识（如 UiOnlineUser）
        /// </summary>
        public string? PageKey { get; set; }

        /// <summary>
        /// 配置 JSON（{"fields":["account","deviceType"],"visible":true}）
        /// </summary>
        public string? QueryJson { get; set; }
    }

    /// <summary>
    /// 快捷查询配置返回
    /// </summary>
    /// <remarks>
    /// 故意不叫 *OutDto：它不是实体派生类型，SelfTest 的「OutDto 必须继承同名实体」约定不适用。
    /// </remarks>
    public class UiQueryPrefData
    {
        /// <summary>
        /// 页面标识
        /// </summary>
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 是否读到过配置记录
        /// </summary>
        public bool Found { get; set; }

        /// <summary>
        /// 配置 JSON，null 表示没设过、用页面默认
        /// </summary>
        public string? QueryJson { get; set; }
    }

    /// <summary>
    /// 后台界面品牌：PLAT_CONFIG 里的配置编码（平台配置页面可直接编辑这几行）
    /// </summary>
    /// <remarks>
    /// 只存“能被界面直接渲染”的四个值：名称、Logo 地址、页脚、主色。
    /// 编码统一以 ui. 前缀，读取时按前缀批量取，保存时按编码 upsert。
    /// </remarks>
    public static class UiBrandingCodes
    {
        /// <summary>界面名称（登录页 / 侧栏品牌文字 / 浏览器标题）</summary>
        public const string Title = "ui.title";

        /// <summary>Logo 地址（http(s) 或 /api/file/stream?fileKey=…），留空则用名称首字当图标。</summary>
        public const string Logo = "ui.logo";

        /// <summary>页脚文字</summary>
        public const string Footer = "ui.footer";

        /// <summary>主题主色（CSS 颜色值）</summary>
        public const string PrimaryColor = "ui.primaryColor";

        /// <summary>默认打开显示菜单页签（菜单 Path）</summary>
        public const string HomePath = "ui.homePath";

        /// <summary>全部品牌编码</summary>
        public static readonly string[] All = { Title, Logo, Footer, PrimaryColor, HomePath };
    }

    /// <summary>
    /// 品牌设置读取结果
    /// </summary>
    public class UiBrandingOut
    {
        /// <summary>界面名称</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Logo 地址</summary>
        public string? Logo { get; set; }

        /// <summary>页脚文字</summary>
        public string? Footer { get; set; }

        /// <summary>主题主色</summary>
        public string PrimaryColor { get; set; } = "#0d6efd";

        /// <summary>
        /// 默认打开显示菜单页签（菜单 Path，如 /sys/user；空 = 首页）
        /// </summary>
        public string? HomePath { get; set; }

        /// <summary>是否已经保存过数据库配置（false 表示当前用的是 appsettings 默认值）</summary>
        public bool FromDatabase { get; set; }

        /// <summary>
        /// 作用域：platform = 平台配置（PLAT_CONFIG），tenant = 租户配置（SYS_CONFIG）
        /// </summary>
        public string Scope { get; set; } = "platform";

        /// <summary>
        /// 租户配置对应的租户编码（Scope = tenant 时有值）
        /// </summary>
        public string? TenantCode { get; set; }
    }

    /// <summary>
    /// 品牌设置保存请求
    /// </summary>
    public class UiBrandingSave
    {
        /// <summary>界面名称</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Logo 地址</summary>
        public string? Logo { get; set; }

        /// <summary>页脚文字</summary>
        public string? Footer { get; set; }

        /// <summary>主题主色</summary>
        public string? PrimaryColor { get; set; }

        /// <summary>默认打开显示菜单页签（菜单 Path；空 = 首页）</summary>
        public string? HomePath { get; set; }
    }

    /// <summary>
    /// 表格偏好返回（故意不叫 *OutDto：它不是实体派生类型）
    /// </summary>
    public class UiGridPrefData
    {
        /// <summary>
        /// 页面标识
        /// </summary>
        public string PageKey { get; set; } = string.Empty;

        /// <summary>
        /// 是否读到过偏好记录
        /// </summary>
        public bool Found { get; set; }

        /// <summary>
        /// 列配置 JSON
        /// </summary>
        public string? ColumnsJson { get; set; }

        /// <summary>
        /// 默认排序字段
        /// </summary>
        public string? SortField { get; set; }

        /// <summary>
        /// 默认是否降序
        /// </summary>
        public bool SortDesc { get; set; }

        /// <summary>
        /// 每页条数，0 表示没设过，按页面默认值走
        /// </summary>
        public int PageSize { get; set; }

        /// <summary>
        /// 是否显示表头下的「查询行」（null 表示没设过，按默认显示处理）
        /// </summary>
        public bool? ShowFilterRow { get; set; }

        /// <summary>
        /// 本次返回的是不是「页面默认」（用户没设过偏好时回落到管理员设置的默认列）
        /// </summary>
        public bool IsDefault { get; set; }

        /// <summary>
        /// 该页面是否已由管理员设置过默认（界面据此决定「恢复默认」提示哪一套）
        /// </summary>
        public bool HasDefault { get; set; }
    }

    /// <summary>
    /// 租户侧“内部 Socket、单点登录”相关开关（存在 SYS_CONFIG 的 sys.singleLogin 行）
    /// </summary>
    /// <remarks>
    /// 故意不叫 *OutDto：它不是实体派生类型，SelfTest 的“OutDto 必须继承同名实体”约定不适用。
    /// 关掉时不主动踢人（旧会话仍会在令牌被覆盖后失效），打开时新登录会立刻把旧连接踢下线并弹窗提示。
    /// </remarks>
    public class UiTenantSettingDto
    {
        /// <summary>单点登录：同一账号只保留最新登录，新登录立刻踢掉旧连接</summary>
        public bool SingleLogin { get; set; }

        /// <summary>当前作用域标识：平台是 PLATFORM，租户是租户编码</summary>
        public string? Scope { get; set; }

        /// <summary>开关行的编码（固定值，便于在系统配置里找到）</summary>
        public string Code { get; set; } = "sys.singleLogin";

        /// <summary>开关行的名称（系统配置页面显示用）</summary>
        public string Name { get; set; } = "单点登录";
    }

    /// <summary>
    /// 登录验证码开关（存在 SYS_CONFIG 的 sys.loginCaptcha 行；平台一行 + 每个租户一行）
    /// </summary>
    /// <remarks>
    /// 同样不叫 *OutDto（不是实体派生）。取值优先级：本作用域行 → 平台行 → appsettings 的
    /// Security:LoginCaptcha → 默认 true；Inherited 为 true 表示本作用域没有独立配置行，页面提示“跟随上级”。
    /// </remarks>
    public class UiLoginSettingDto
    {
        /// <summary>是否要求登录验证码</summary>
        public bool LoginCaptcha { get; set; }

        /// <summary>本作用域没有自己的配置行时为 true（值继承自平台行或配置文件）</summary>
        public bool Inherited { get; set; }

        /// <summary>当前作用域标识：平台是 PLATFORM，租户是租户编码</summary>
        public string? Scope { get; set; }

        /// <summary>开关行的编码（固定值，便于在系统配置里找到）</summary>
        public string Code { get; set; } = "sys.loginCaptcha";

        /// <summary>开关行的名称（系统配置页面显示用）</summary>
        public string Name { get; set; } = "登录验证码";
    }

    /// <summary>
    /// 打印预览开关（存在 SYS_CONFIG 的 sys.printPreview 行；平台一行 + 每个租户一行）
    /// </summary>
    /// <remarks>
    /// 语义：打开（默认）时，打印服务的「预览打印」先弹预览界面，用户看清楚再调浏览器打印；
    /// 关闭后不再弹预览界面，取了模板正文就直接调起浏览器打印对话框。
    /// 取值优先级：本作用域行 → 平台行 → 默认开启；Inherited 为 true 表示本作用域没有独立配置行。
    /// 同样不是实体派生类型，所以不叫 *OutDto。
    /// </remarks>
    public class UiPrintSettingDto
    {
        /// <summary>是否先弹预览界面（false = 直接调浏览器打印）</summary>
        public bool PrintPreview { get; set; } = true;

        /// <summary>本作用域没有自己的配置行时为 true（值继承自平台行或默认开启）</summary>
        public bool Inherited { get; set; }

        /// <summary>当前作用域标识：平台是 PLATFORM，租户是租户编码</summary>
        public string? Scope { get; set; }

        /// <summary>开关行的编码（固定值，便于在系统配置里找到）</summary>
        public string Code { get; set; } = "sys.printPreview";

        /// <summary>开关行的名称（系统配置页面显示用）</summary>
        public string Name { get; set; } = "打印预览";
    }

    /// <summary>
    /// 设备单点登录开关（存在 SYS_CONFIG 的平台行：Code = sys.deviceLogin，TenantId = PLATFORM）
    /// </summary>
    /// <remarks>
    /// 语义：同一台设备（浏览器 / App 安装实例，按设备 Cookie + 服务端指纹识别）同时只允许登录一个账户。
    /// 关闭后同设备可以同时登录平台账号与租户账号（各自界面都能用）；没有配置行时按开启处理
    /// （框架一直就是这么拦的，开关只是把这条规则变成可配置项）。这不是实体派生类型，所以不叫 *OutDto。
    /// </remarks>
    public class UiDeviceSingleLoginDto
    {
        /// <summary>是否开启「一台设备只允许登录一个账户」</summary>
        public bool DeviceSingleLogin { get; set; } = true;

        /// <summary>当前作用域标识：固定为 PLATFORM（开关只有平台一行）</summary>
        public string? Scope { get; set; }

        /// <summary>开关行的编码（固定值，便于在系统配置里找到）</summary>
        public string Code { get; set; } = "sys.deviceLogin";

        /// <summary>开关行的名称（系统配置页面显示用）</summary>
        public string Name { get; set; } = "设备单点登录";
    }

    /// <summary>
    /// 登录页身份切换开关（存在 SYS_CONFIG 的平台行：Code = sys.loginSwitch，TenantId = PLATFORM）
    /// </summary>
    /// <remarks>
    /// 语义：登录卡右上角要不要显示「平台管理登录 / 租户用户登录」的互跳按钮。
    /// 默认（没有配置行）不显示——对外主入口不把平台管理登录摆给所有租户用户看，
    /// 需要时由平台管理员在「平台配置 → 登录切换」打开；平台入口本身仍然可直接输 /admin/plat-login。
    /// 这不是实体派生类型，所以不叫 *OutDto。
    /// </remarks>
    public class UiLoginSwitchDto
    {
        /// <summary>是否在登录页显示身份切换按钮</summary>
        public bool LoginSwitch { get; set; }

        /// <summary>当前作用域标识：固定为 PLATFORM（开关只有平台一行）</summary>
        public string? Scope { get; set; }

        /// <summary>开关行的编码（固定值，便于在系统配置里找到）</summary>
        public string Code { get; set; } = "sys.loginSwitch";

        /// <summary>开关行的名称（系统配置页面显示用）</summary>
        public string Name { get; set; } = "登录切换";
    }
}

namespace BaseCore
{
    /// <summary>
    /// 登录验证码开关的解析入参（给界面登录端点用：登录还没拿到身份，只能带租户编码）。
    /// </summary>
    public class UiLoginScopeRequest
    {
        /// <summary>租户编码；为空表示平台登录，读平台行</summary>
        public string? TenantCode { get; set; }
    }
}