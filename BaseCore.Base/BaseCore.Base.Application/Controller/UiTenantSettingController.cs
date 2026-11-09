using BaseCore.DBCore.Model;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 租户级开关（当前只有“单点登录 / 内部 Socket”一项）
    /// </summary>
    /// <remarks>
    /// 开关存在租户自己的 SYS_CONFIG 里（编码 <c>sys.singleLogin</c>），这样
    /// ① 用户能在“系统配置”网格里直接看到这一行；
    /// ② 平台与各租户互不影响；
    /// ③ 登录端点可以在发 Cookie 前读一次，决定要不要推送强制下线。
    /// SYS_CONFIG 只有 code/name/value 三列业务字段，说明文字放 att1（10 字符以内）。
    /// 动作名取 Load/Save，不落 Get/List/Add/Upd/Del 前缀，不会被权限码约定拦下。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "租户设置", Description = "租户级开关")]
    public class UiTenantSettingController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>单点登录开关在 SYS_CONFIG 里的编码</summary>
        public const string SingleLoginCode = "sys.singleLogin";

        /// <summary>单点登录开关在 SYS_CONFIG 里的名称</summary>
        public const string SingleLoginName = "单点登录";

        /// <summary>
        /// 读取当前作用域的开关；没有配置行时补一行 false（这样用户能在系统配置里看到并修改）
        /// </summary>
        /// <remarks>
        /// 平台身份读写的也是 SYS_CONFIG 里的一行，作用域占位值 <see cref="PlatformScope"/>，
        /// 与登录验证码开关的做法一致：平台管理员改的是“平台账号自己的单点登录”，
        /// 各租户仍在自己租户的行里各管各的，互不影响。
        /// </remarks>
        [HttpPost]
        public async Task<UiTenantSettingDto> Load()
        {
            var scope = CurrentScope();
            var row = await FindAsync(scope);
            if (row is null)
            {
                await UpsertAsync(scope, false);
                row = await FindAsync(scope);
            }

            return new UiTenantSettingDto
            {
                SingleLogin = ParseBool(row?.Value),
                Scope = scope,
                Code = SingleLoginCode,
                Name = string.IsNullOrWhiteSpace(row?.Name) ? SingleLoginName : row!.Name!
            };
        }

        /// <summary>
        /// 保存当前作用域的开关（平台管理员改平台账号的，租户管理员改自己租户的）
        /// </summary>
        [HttpPost]
        public async Task<bool> Save(UiTenantSettingDto data)
        {
            await UpsertAsync(CurrentScope(), data?.SingleLogin == true);
            return true;
        }

        /// <summary>
        /// 登录端点用的只读判定：平台身份（没有租户）一律按关闭处理。
        /// </summary>
        public static async Task<bool> IsSingleLoginEnabledAsync(ISqlSugarClient db, string? tenantCode)
        {
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                return false;
            }

            var value = await db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == tenantCode)
                .Where(x => x.Code == SingleLoginCode)
                .Select(x => x.Value)
                .FirstAsync();
            return ParseBool(value);
        }

        private async Task<SysConfig?> FindAsync(string tenantCode) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == tenantCode)
                .Where(x => x.Code == SingleLoginCode)
                .FirstAsync();

        private async Task UpsertAsync(string tenantCode, bool enabled)
        {
            var value = enabled ? "true" : "false";
            var row = await FindAsync(tenantCode);
            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;
            var hint = enabled ? "已开启" : "已关闭";

            if (row is null)
            {
                await Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = SingleLoginCode,
                    Name = SingleLoginName,
                    Value = value,
                    Att1 = hint,
                    TenantId = tenantCode,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
                return;
            }

            row.Value = value;
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? SingleLoginName : row.Name;
            row.Att1 = hint;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await Db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.Att1, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        /// <summary>平台行的租户编码占位值（与登录验证码开关共用同一个约定）</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>
        /// 当前作用域：平台身份读写平台行（PLATFORM），租户身份读写自己租户的行。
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
