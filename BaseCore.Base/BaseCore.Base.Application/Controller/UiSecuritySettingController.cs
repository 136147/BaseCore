using BaseCore.DBCore.Model;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 安全类运行期配置：默认密码、JWT 超时（存在 SYS_CONFIG，平台一行 + 每租户各一行）
    /// </summary>
    /// <remarks>
    /// 为什么要写进 SYS_CONFIG 而不是只读配置文件：
    /// ①用户要能在「系统配置」「平台配置」「平台基础数据」三处直接改，改配置文件必须重启；
    /// ②平台行是全局默认，租户行可以各自覆盖，互不影响；
    /// ③新增用户（取默认密码）与登录签发令牌（取超时）都在请求里读一次，见 RuntimeSettingHelper 的 30 秒缓存。
    ///
    /// 取值优先级：本租户行 → 平台行 → 兜底（默认密码 123456 / JWT 取 jwt.json 的 ExpiredTime）。
    /// 保存 0 或空值等于“删掉本作用域的配置行”，让它回落到上级/兜底。
    /// 动作名取 Load/Save，不落 Get/List/Add/Upd/Del 前缀，不会被权限码约定误拦；Save 的权限在 JwtHandler 里显式登记。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "安全设置", Description = "默认密码与 JWT 超时")]
    public class UiSecuritySettingController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 读取当前作用域生效的默认密码与 JWT 超时
        /// </summary>
        [HttpPost]
        public async Task<UiSecuritySettingDto> Load()
        {
            var scope = CurrentScope();
            var isPlatform = string.Equals(scope, RuntimeSettingHelper.PlatformScope, StringComparison.Ordinal);

            // 本作用域自己的行（没有就是空：表示跟随上级）
            var ownPassword = await ReadValueAsync(RuntimeSettingHelper.DefaultPasswordCode, scope);
            var ownJwtText = await ReadValueAsync(RuntimeSettingHelper.JwtExpiredCode, scope);
            int.TryParse(ownJwtText, out var ownJwtMinutes);
            var hasOwnPassword = !string.IsNullOrWhiteSpace(ownPassword);
            var hasOwnJwt = ownJwtMinutes > 0;

            // 平台行（租户页要显示「上级默认是多少」，平台页自己就是最高一级，不需要再读一遍）
            var platformPassword = isPlatform ? null : await ReadValueAsync(RuntimeSettingHelper.DefaultPasswordCode, RuntimeSettingHelper.PlatformScope);
            int.TryParse(isPlatform ? null : await ReadValueAsync(RuntimeSettingHelper.JwtExpiredCode, RuntimeSettingHelper.PlatformScope), out var platformJwtMinutes);
            var hasPlatformPassword = !string.IsNullOrWhiteSpace(platformPassword);
            var hasPlatformJwt = platformJwtMinutes > 0;

            var dto = new UiSecuritySettingDto
            {
                Scope = scope,
                DefaultPassword = RuntimeSettingHelper.ResolveDefaultPassword(Db, scope),
                JwtExpiredMinutes = RuntimeSettingHelper.ResolveJwtExpiredMinutes(Db, scope),
                // 平台是最高一级，没有“上级”：平台没配就是用了兜底值
                DefaultPasswordInherited = !hasOwnPassword,
                JwtExpiredInherited = !hasOwnJwt,
                FallbackJwtExpiredMinutes = JWTConfigHelper.ExpiredTime,

                // 界面用：本作用域值单独给，别拿生效值当输入框的值
                OwnDefaultPassword = hasOwnPassword ? ownPassword : null,
                OwnJwtExpiredMinutes = hasOwnJwt ? ownJwtMinutes : 0,
                PlatformDefaultPassword = hasPlatformPassword ? platformPassword : null,
                PlatformJwtExpiredMinutes = hasPlatformJwt ? platformJwtMinutes : 0,
                DefaultPasswordSource = hasOwnPassword ? "own" : (hasPlatformPassword ? "platform" : "fallback"),
                JwtExpiredSource = hasOwnJwt ? "own" : (hasPlatformJwt ? "platform" : "file"),
            };

            return dto;
        }

        /// <summary>
        /// 保存当前作用域的默认密码 / JWT 超时
        /// </summary>
        /// <remarks>
        /// 默认密码留空 = 删掉本作用域行（回落到平台行或 123456）；
        /// JWT 超时留空或 ≤0 = 删掉本作用域行（回落到平台行或服务配置文件）；
        /// 默认密码长度 6~32，超出范围直接报错，避免把 1 位密码当成默认密码。
        /// </remarks>
        [HttpPost]
        public async Task<bool> Save(UiSecuritySettingDto data)
        {
            var scope = CurrentScope();

            var password = data?.DefaultPassword?.Trim();
            if (!string.IsNullOrEmpty(password))
            {
                if (password.Length < 6 || password.Length > 32)
                {
                    throw Oops.Oh("默认密码长度需在 6 - 32 位之间！");
                }

                await UpsertAsync(RuntimeSettingHelper.DefaultPasswordCode, RuntimeSettingHelper.DefaultPasswordName, password, scope);
            }
            else if (data is not null)
            {
                // 明确留空表示“清除本作用域配置，跟随上级”，不是“不修改”
                await DeleteAsync(RuntimeSettingHelper.DefaultPasswordCode, scope);
            }

            if (data is not null)
            {
                var minutes = data.JwtExpiredMinutes;
                if (minutes > 0)
                {
                    await UpsertAsync(RuntimeSettingHelper.JwtExpiredCode, RuntimeSettingHelper.JwtExpiredName, minutes.ToString(), scope);
                }
                else
                {
                    await DeleteAsync(RuntimeSettingHelper.JwtExpiredCode, scope);
                }
            }

            // 改完立即失效缓存，不用等 30 秒
            RuntimeSettingHelper.Invalidate();
            return true;
        }

        /// <summary>
        /// 登录签发令牌时用的只读解析：入参带租户编码（为空表示平台登录）。
        /// </summary>
        public static int ResolveJwtExpiredMinutes(ISqlSugarClient db, string? tenantCode)
            => RuntimeSettingHelper.ResolveJwtExpiredMinutes(db, tenantCode);

        private async Task<bool> HasOwnJwtAsync(string scope)
        {
            var value = await ReadValueAsync(RuntimeSettingHelper.JwtExpiredCode, scope);
            return int.TryParse(value, out var minutes) && minutes > 0;
        }

        private async Task<string?> ReadValueAsync(string code, string scope) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == code)
                .Select(x => x.Value)
                .FirstAsync();

        private async Task<SysConfig?> FindAsync(string code, string scope) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == code)
                .FirstAsync();

        private async Task UpsertAsync(string code, string name, string value, string scope)
        {
            var row = await FindAsync(code, scope);
            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;

            if (row is null)
            {
                await Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = name,
                    Value = value,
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
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? name : row.Name;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await Db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        private async Task DeleteAsync(string code, string scope)
        {
            var row = await FindAsync(code, scope);
            if (row is null)
            {
                return;
            }

            // 软删后唯一索引仍占着编码，下次保存会撞 23505；这里直接硬删（配置行没有审计价值）
            await Db.Deleteable<SysConfig>()
                .Where(x => x.Id == row.Id)
                .ExecuteCommandAsync();
        }

        /// <summary>
        /// 当前作用域：平台身份读写平台行（PLATFORM），租户身份读写自己租户的行。
        /// 基础数据页带 X-Act-Tenant 时以数据租户为准。
        /// </summary>
        private static string CurrentScope()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            var actTenant = HttpContextHelper.ActTenantId;
            if (!string.IsNullOrWhiteSpace(actTenant))
            {
                return actTenant!;
            }

            if (isPlatformUser)
            {
                return RuntimeSettingHelper.PlatformScope;
            }

            var tenantCode = HttpContextHelper.TenantId;
            return string.IsNullOrWhiteSpace(tenantCode) ? RuntimeSettingHelper.PlatformScope : tenantCode!;
        }
    }
}
