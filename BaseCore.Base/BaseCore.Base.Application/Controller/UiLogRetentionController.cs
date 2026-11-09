using BaseCore.DBCore.Model;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 日志保留天数（存在 SYS_CONFIG，平台一行 + 每租户各一行）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么用运行期配置而不是配置文件：日志清理任务每轮都按租户读一次
    /// <see cref="RuntimeSettingHelper.ResolveLogRetentionDays"/>（30 秒缓存），
    /// 改配置不用重启；平台行是全局默认，租户行可以各自覆盖，互不影响。
    /// </para>
    /// <para>
    /// 取值优先级：本租户行 → 平台行 → 兜底 <see cref="RuntimeSettingHelper.DefaultLogRetentionDays"/>（180 天）。
    /// 保存 0 或留空 = 删掉本作用域的配置行，回落到上级/兜底（与安全设置页的行为一致）。
    /// </para>
    /// <para>
    /// 动作名取 Load/Save，不落 Get/List/Add/Upd/Del 前缀，不会被权限码约定拦下；
    /// Save 的权限码在 JwtHandler.CustomActionPermissions 里显式登记（与 UiSecuritySetting.Save 同一口径）。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "日志保留", Description = "日志保留天数")]
    public class UiLogRetentionController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>允许填写的最小天数</summary>
        public const int MinDays = 1;

        /// <summary>允许填写的最大天数（10 年）</summary>
        public const int MaxDays = 3650;

        /// <summary>
        /// 读取当前作用域生效的日志保留天数（顺带告诉界面「本作用域自己配了多少」）
        /// </summary>
        [HttpPost]
        public async Task<UiLogRetentionDto> Load()
        {
            var scope = CurrentScope();
            var isPlatform = string.Equals(scope, RuntimeSettingHelper.PlatformScope, StringComparison.Ordinal);

            var ownDays = ParseDays(await ReadValueAsync(RuntimeSettingHelper.LogRetentionCode, scope));
            var platformDays = isPlatform
                ? 0
                : ParseDays(await ReadValueAsync(RuntimeSettingHelper.LogRetentionCode, RuntimeSettingHelper.PlatformScope));

            return new UiLogRetentionDto
            {
                Scope = scope,
                OwnDays = ownDays,
                EffectiveDays = RuntimeSettingHelper.ResolveLogRetentionDays(Db, scope),
                Inherited = ownDays <= 0,
                PlatformDays = platformDays,
                Source = ownDays > 0 ? "own" : (platformDays > 0 ? "platform" : "default"),
                DefaultDays = RuntimeSettingHelper.DefaultLogRetentionDays,
                MinDays = MinDays,
                MaxDays = MaxDays
            };
        }

        /// <summary>
        /// 保存当前作用域的日志保留天数：1 - 3650 天写入本作用域行，0 或空 = 清除本作用域行（跟随上级）
        /// </summary>
        [HttpPost]
        public async Task<bool> Save(UiLogRetentionDto data)
        {
            var scope = CurrentScope();
            var days = data?.OwnDays ?? 0;

            if (days <= 0)
            {
                await DeleteAsync(scope);
            }
            else
            {
                if (days < MinDays || days > MaxDays)
                {
                    throw Oops.Oh($"日志保留天数需在 {MinDays} - {MaxDays} 天之间！");
                }

                await UpsertAsync(days, scope);
            }

            // 改完立即失效缓存，清理任务下一轮就用新值（见 RuntimeSettingHelper.ReadCached）
            RuntimeSettingHelper.Invalidate();
            return true;
        }

        private async Task<string?> ReadValueAsync(string code, string scope) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == code)
                .Select(x => x.Value)
                .FirstAsync();

        private async Task<SysConfig?> FindAsync(string scope) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == RuntimeSettingHelper.LogRetentionCode)
                .FirstAsync();

        private async Task UpsertAsync(int days, string scope)
        {
            var value = days.ToString();
            var row = await FindAsync(scope);
            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;

            if (row is null)
            {
                await Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = RuntimeSettingHelper.LogRetentionCode,
                    Name = RuntimeSettingHelper.LogRetentionName,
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
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? RuntimeSettingHelper.LogRetentionName : row.Name;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await Db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        private async Task DeleteAsync(string scope)
        {
            var row = await FindAsync(scope);
            if (row is null)
            {
                return;
            }

            // 软删后 (Code, TenantId) 唯一索引仍占着编码，下次保存会撞 23505；配置行没有审计价值，直接硬删。
            await Db.Deleteable<SysConfig>()
                .Where(x => x.Id == row.Id)
                .ExecuteCommandAsync();
        }

        /// <summary>空/非数字/越界一律当成「没配」（0），交给上层回落到平台行或默认值。</summary>
        private static int ParseDays(string? value)
            => int.TryParse(value?.Trim(), out var days) && days >= MinDays && days <= MaxDays ? days : 0;

        /// <summary>
        /// 当前作用域：平台身份读写平台行（PLATFORM），租户身份读写自己租户的行；
        /// 基础数据页带 X-Act-Tenant 时以数据租户为准（与移动端/平台侧维护模板保持一致）。
        /// </summary>
        private static string CurrentScope()
        {
            var actTenant = HttpContextHelper.ActTenantId;
            if (!string.IsNullOrWhiteSpace(actTenant))
            {
                return actTenant!;
            }

            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return RuntimeSettingHelper.PlatformScope;
            }

            var tenantCode = HttpContextHelper.TenantId;
            return string.IsNullOrWhiteSpace(tenantCode) ? RuntimeSettingHelper.PlatformScope : tenantCode!;
        }
    }
}
