using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 租户基础数据初始化
    /// </summary>
    /// <remarks>
    /// 背景：租户审核通过后，系统配置 / 数据字典 / 导入配置 / 菜单管理这些页必须是“有内容”的，
    /// 否则租户管理员登录进去看到的是空白页，还得手工一条条补。
    /// 做法：平台维护一份<b>模板租户</b>（编码 <see cref="TemplateTenantCode"/>，SYS_TENANT.IsSystem=true）的基础数据，
    /// 每个租户审核通过时把模板数据整份拷贝到该租户下，并自动建一个可登录的租户管理员账号。
    /// 拷贝是幂等的：同编码的行已存在就跳过，所以重复启用/重复调用不会重复插入。
    /// </remarks>
    public static partial class TenantInitService
    {
        #region 类头与租户初始化入口

        /// <summary>模板租户编码（平台维护的“标准基础数据”存放处，登录页下拉里不显示）</summary>
        public const string TemplateTenantCode = "BASEDATA";

        /// <summary>新建租户时自动创建的管理员账号后缀：<c>{租户编码}Admin</c>（如 GFGGAdmin）</summary>
        public const string AdminAccountSuffix = "Admin";

        /// <summary>老版本的管理员账号后缀（<c>{租户编码小写}admin</c>），只用于升级兼容：命中时把账号改名而不是新建一个</summary>
        private const string LegacyAdminAccountSuffix = "admin";

        /// <summary>自动创建的管理员初始密码（仅首次创建，不覆盖已改过的密码）</summary>
        public const string AdminDefaultPassword = "Tenant@2026";

        /// <summary>初始化后租户管理员角色名</summary>
        public const string TenantAdminRoleName = "租户管理员";

        /// <summary>
        /// 登录验证码开关在 SYS_CONFIG 里的编码（与 <c>UiLoginSettingController.LoginCaptchaCode</c> 同值）。
        /// 这里只用字面量，不引用界面/接口程序集（本程序集不依赖它们）。
        /// </summary>
        private const string LoginCaptchaConfigCode = "sys.loginCaptcha";

        /// <summary>
        /// 把模板租户的基础数据拷贝给指定租户（幂等）
        /// </summary>
        /// <returns>true 表示已执行（含“本来就有、全部跳过”），false 表示模板数据缺失无法初始化</returns>
        public static bool Initialize(ISqlSugarClient db, string? tenantCode, decimal operatorId)
        {
            var code = (tenantCode ?? string.Empty).Trim().ToUpperInvariant();
            if (code.Length == 0 || code == TemplateTenantCode || code == "PLATFORM")
            {
                // 模板自身与平台租户不需要（也不允许）被初始化
                return false;
            }

            EnsureTemplateTenant(db);

            var hasTemplateMenus = db.Queryable<SysMenu>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == TemplateTenantCode && !x.IsDeleted)
                .Any();

            if (!hasTemplateMenus)
            {
                LogSaveHelper.LogSaveError($"租户 {code} 初始化跳过：模板租户 {TemplateTenantCode} 还没有菜单数据", "TenantInit");
                return false;
            }

            var menuCount = CopyMenus(db, TemplateTenantCode, code, operatorId);
            var configCount = CopyConfigs(db, TemplateTenantCode, code, operatorId);
            var paramTypeCount = CopyParamTypes(db, TemplateTenantCode, code, operatorId);
            var paramCount = CopyParams(db, TemplateTenantCode, code, operatorId);
            var importCount = CopyImportConfigs(db, TemplateTenantCode, code, operatorId);
            // 流水号规则：接口令牌「生成编码」用的 SYS_API_TOKEN 等规则按模板拷一份，序号从起始值重新开始
            var numberRuleCount = CopyNumberRules(db, TemplateTenantCode, code, operatorId);
            // 应用配置：菜单「所属应用」下拉依赖的应用清单（local / jobhost / printhost 等）
            var appCount = CopyApps(db, TemplateTenantCode, code, operatorId);
            // 数据库连接：模板租户维护的清单（默认就有「local 本机数据库」）整份拷过去
            var dbConnectionCount = CopyDbConnections(db, TemplateTenantCode, code, operatorId);

            // 角色初始化：模板租户维护的租户角色（含菜单授权）整份拷过去，再确保有一个管理员角色
            var roleStats = CopyRoles(db, TemplateTenantCode, code, operatorId);
            EnsureTenantAdmin(db, code, operatorId);

            LogSaveHelper.LogSysData(
                $"租户 {code} 基础数据初始化完成：菜单 +{menuCount}、系统配置 +{configCount}、字典类型 +{paramTypeCount}、字典项 +{paramCount}、导入配置 +{importCount}、流水号规则 +{numberRuleCount}、应用配置 +{appCount}、数据库连接 +{dbConnectionCount}、" +
                $"租户角色 +{roleStats.Roles}（授权 +{roleStats.Permissions}）；管理员账号 {code}{AdminAccountSuffix}（首次创建密码 {AdminDefaultPassword}）",
                "TenantInit");

            return true;
        }

        /// <summary>异步包装（初始化本身是同步的 SQL 批处理，这里只避免调用方写两套）</summary>
        public static Task<bool> InitializeAsync(ISqlSugarClient db, string? tenantCode, decimal operatorId)
            => Task.FromResult(Initialize(db, tenantCode, operatorId));

        #endregion
    }
}
