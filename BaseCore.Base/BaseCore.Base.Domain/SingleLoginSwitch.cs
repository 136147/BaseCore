using BaseCore.DBCore.Model;
using SqlSugar;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 单点登录开关：同一账号只保留最新一次登录，旧会话作废。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 开关是 SYS_CONFIG 里的一行（Code = <see cref="Code"/>）：
    /// 平台管理员改的是 TenantId = <see cref="PlatformScope"/> 的平台行，
    /// 租户管理员改的是自己租户编码的行。改完下一次登录就生效，不用重启。
    /// </para>
    /// <para>
    /// 打开：登录成功后作废该账号的其它登录会话（删除登录缓存 + 在线表置离线），
    /// 旧界面因为拿不到登录缓存，下一个接口请求就 401；管理后台还会推送强制下线，旧界面直接回登录页。
    /// 关闭：每次登录各用一份登录缓存（缓存 Key 带会话标识），多台设备可以同时在线，
    /// 旧界面既不会被踢，令牌也不会失效。
    /// </para>
    /// </remarks>
    public static class SingleLoginSwitch
    {
        /// <summary>开关在 SYS_CONFIG 里的编码（与 <c>UiTenantSettingController.SingleLoginCode</c> 一致）</summary>
        public const string Code = "sys.singleLogin";

        /// <summary>开关在 SYS_CONFIG 里的名称</summary>
        public const string Name = "单点登录";

        /// <summary>平台行的租户编码占位值</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>没有配置行时的默认值：关闭（历史行为是多端各自在线，只有显式打开才互踢）</summary>
        public const bool DefaultEnabled = false;

        /// <summary>
        /// 读取指定租户（平台传 <see cref="PlatformScope"/>）的开关值。
        /// 调用方负责传入 <see cref="ISqlSugarClient"/>：领域服务里没有直接注入，需要通过已有服务的 <c>Db</c> 属性拿。
        /// </summary>
        public static async Task<bool> IsEnabledAsync(ISqlSugarClient? db, string? tenantCode)
        {
            if (db is null || string.IsNullOrWhiteSpace(tenantCode))
            {
                return DefaultEnabled;
            }

            try
            {
                var value = await db.Queryable<SysConfig>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.TenantId == tenantCode)
                    .Where(x => x.Code == Code)
                    .Select(x => x.Value)
                    .FirstAsync();

                return bool.TryParse(value, out var parsed) && parsed;
            }
            catch
            {
                // 库读不出来时按默认值（关闭）处理，避免把正常登录链路卡成 500
                return DefaultEnabled;
            }
        }
    }
}
