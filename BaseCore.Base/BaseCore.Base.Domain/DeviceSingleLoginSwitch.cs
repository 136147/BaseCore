using BaseCore.DBCore.Model;
using SqlSugar;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 设备单点登录开关：一台设备（浏览器 / App 安装实例）同时只允许登录一个账户。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这条规则本身早就在登录链路里（<see cref="LoginSessionHelper.EnforceDeviceSingleAccountAsync"/>），
    /// 但一直是硬编码、关不掉；现在把它挪到 SYS_CONFIG 的平台行
    /// （Code = <see cref="Code"/>，TenantId = <see cref="PlatformScope"/>），
    /// 由「平台管理 → 平台配置 → 设备单点登录」勾选，改完下一次登录就生效，不用重启。
    /// </para>
    /// <para>
    /// 没有配置行时按 <see cref="DefaultEnabled"/> = true 处理：保持历史行为（本来就在拦），
    /// 只有管理员显式关掉才放开。库读不出来（异常）也按开启处理，宁可不放开。
    /// </para>
    /// </remarks>
    public static class DeviceSingleLoginSwitch
    {
        /// <summary>开关在 SYS_CONFIG 里的编码（sys_config.code 只有 20 字符，别写超）</summary>
        public const string Code = "sys.deviceLogin";

        /// <summary>开关在 SYS_CONFIG 里的名称</summary>
        public const string Name = "设备单点登录";

        /// <summary>平台行的租户编码占位值（与登录验证码开关一致）</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>没有配置行时的默认值：开启（历史行为就是一台设备一个账户）</summary>
        public const bool DefaultEnabled = true;

        /// <summary>
        /// 读取平台行开关。调用方负责传入当前作用域的 <see cref="ISqlSugarClient"/>
        /// （领域服务里没有直接注入，需要通过已有服务的 <c>Db</c> 属性拿）。
        /// </summary>
        public static async Task<bool> IsEnabledAsync(ISqlSugarClient? db)
        {
            if (db is null)
            {
                return DefaultEnabled;
            }

            var row = await db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == PlatformScope)
                .Where(x => x.Code == Code)
                .FirstAsync();

            return row is null ? DefaultEnabled : (bool.TryParse(row.Value, out var parsed) && parsed);
        }
    }
}
