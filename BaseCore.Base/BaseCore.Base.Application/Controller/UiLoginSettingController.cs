using BaseCore.DBCore.Model;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 登录验证码开关（平台一行 + 每个租户一行，存在 SYS_CONFIG 里）
    /// </summary>
    /// <remarks>
    /// 为什么要写进 SYS_CONFIG 而不是只读配置文件：
    /// ①用户要能在“系统配置”页直接勾选启停，改配置文件必须重启；
    /// ②平台与各租户可以各自决定要不要验证码，互不影响；
    /// ③登录端点（/admin/api/login）在签发 Cookie 之前读一次，决定这一轮要不要校验验证码。
    ///
    /// 取值优先级：本作用域行 → 平台行（仅租户身份）→ appsettings 的 Security:LoginCaptcha → 默认 true。
    /// SYS_CONFIG 只有 code/name/value 三个业务列，说明文字放 att1（100 字符内）。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "登录设置", Description = "登录验证码开关")]
    public class UiLoginSettingController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>登录验证码开关在 SYS_CONFIG 里的编码</summary>
        public const string LoginCaptchaCode = "sys.loginCaptcha";

        /// <summary>登录验证码开关在 SYS_CONFIG 里的名称</summary>
        public const string LoginCaptchaName = "登录验证码";

        /// <summary>平台行的租户编码占位值</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>
        /// 读取当前作用域的开关；本作用域没有配置行时不补行，只把继承来的值回显出来
        /// （<see cref="UiLoginSettingDto.Inherited"/> = true 表示“跟随上级”）。
        /// </summary>
        [HttpPost]
        public async Task<UiLoginSettingDto> Load()
        {
            var scope = CurrentScope();
            var own = await FindAsync(scope);
            var platform = string.Equals(scope, PlatformScope, StringComparison.Ordinal) ? null : await FindAsync(PlatformScope);
            var inherited = own is null;
            var value = own is not null
                ? ParseBool(own.Value)
                : platform is not null
                    ? ParseBool(platform.Value)
                    : DefaultEnabled();

            return new UiLoginSettingDto
            {
                LoginCaptcha = value,
                Inherited = inherited,
                Scope = scope,
                Code = LoginCaptchaCode,
                Name = string.IsNullOrWhiteSpace(own?.Name) ? LoginCaptchaName : own!.Name!
            };
        }

        /// <summary>
        /// 保存当前作用域的开关（平台管理员改平台默认，租户管理员改自己租户的）
        /// </summary>
        [HttpPost]
        public async Task<bool> Save(UiLoginSettingDto data)
        {
            await UpsertAsync(CurrentScope(), data?.LoginCaptcha == true);
            return true;
        }

        /// <summary>
        /// 界面登录端点用的只读解析：入参带租户编码（为空表示平台登录），
        /// 优先级：本作用域行 → 平台行 → appsettings → true。
        /// </summary>
        [HttpPost]
        [AllowAnonymous]
        public async Task<UiLoginSettingDto> Resolve(UiLoginScopeRequest data)
        {
            var tenantCode = data?.TenantCode;
            var enabled = await IsCaptchaEnabledAsync(Db, tenantCode);
            return new UiLoginSettingDto
            {
                LoginCaptcha = enabled,
                Inherited = false,
                Scope = string.IsNullOrWhiteSpace(tenantCode) ? PlatformScope : tenantCode,
                Code = LoginCaptchaCode,
                Name = LoginCaptchaName
            };
        }

        /// <summary>
        /// 登录端点用的只读判定：<paramref name="tenantCode"/> 为空表示平台登录。
        /// 优先级：本作用域行 → 平台行 → appsettings → true。
        /// </summary>
        public static async Task<bool> IsCaptchaEnabledAsync(ISqlSugarClient db, string? tenantCode)
        {
            var scope = string.IsNullOrWhiteSpace(tenantCode) ? PlatformScope : tenantCode!;
            var own = await FindRowAsync(db, scope);
            if (own is not null)
            {
                return ParseBool(own.Value);
            }

            if (!string.Equals(scope, PlatformScope, StringComparison.Ordinal))
            {
                var platform = await FindRowAsync(db, PlatformScope);
                if (platform is not null)
                {
                    return ParseBool(platform.Value);
                }
            }

            return DefaultEnabled();
        }

        private static bool DefaultEnabled() =>
            !bool.TryParse(App.Configuration["Security:LoginCaptcha"], out var configured) || configured;

        private async Task<SysConfig?> FindAsync(string scope) => await FindRowAsync(Db, scope);

        private static async Task<SysConfig?> FindRowAsync(ISqlSugarClient db, string scope) =>
            await db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == LoginCaptchaCode)
                .FirstAsync();

        private async Task UpsertAsync(string scope, bool enabled)
        {
            var value = enabled ? "true" : "false";
            var row = await FindAsync(scope);
            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;
            var hint = enabled ? "已开启" : "已关闭";

            if (row is null)
            {
                await Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = LoginCaptchaCode,
                    Name = LoginCaptchaName,
                    Value = value,
                    Att1 = hint,
                    TenantId = scope,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
                return;
            }

            row.Value = value;
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? LoginCaptchaName : row.Name;
            row.Att1 = hint;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await Db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.Att1, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        /// <summary>
        /// 当前作用域：平台身份写平台行（PLATFORM），租户身份写自己租户的行。
        /// </summary>
        private static string CurrentScope()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return PlatformScope;
            }

            var tenantCode = HttpContextHelper.TenantId;
            return string.IsNullOrWhiteSpace(tenantCode) ? PlatformScope : tenantCode!;
        }

        private static bool ParseBool(string? value) =>
            bool.TryParse(value, out var parsed) && parsed;
    }
}
