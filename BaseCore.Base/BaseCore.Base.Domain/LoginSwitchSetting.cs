using BaseCore.DBCore.Model;
using SqlSugar;

namespace BaseCore.Base.Domain
{
    /// <summary>
    /// 登录页身份切换开关：登录卡右上角要不要显示「平台管理登录 / 租户用户登录」的互跳按钮。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这条互跳入口原来是无条件渲染的（2026-11-28 为了让从打印/报表/任务服务退出的人有出口而加回），
    /// 但对外主入口不该把平台管理登录摆给所有租户用户看，所以改成可配置：
    /// 开关存 SYS_CONFIG 的平台行（Code = <see cref="Code"/>，TenantId = <see cref="PlatformScope"/>），
    /// 由「平台管理 → 平台配置 → 登录切换」勾选；登录页只读一次，改完下一次打开登录页就生效。
    /// </para>
    /// <para>
    /// 没有配置行时按 <see cref="DefaultEnabled"/> = false 处理：新库、演示库、老库都默认不显示切换按钮
    /// （平台登录入口仍然可用，直接输 <c>/admin/plat-login</c>，由 <c>/admin/logout?plat=1</c> 等入口进来也行）。
    /// 库读不出来（异常 / 空 db）也按默认值处理，登录页不能因为一个装饰性开关打不开。
    /// </para>
    /// </remarks>
    public static class LoginSwitchSetting
    {
        /// <summary>开关在 SYS_CONFIG 里的编码（sys_config.code 只有 20 字符，别写超）</summary>
        public const string Code = "sys.loginSwitch";

        /// <summary>开关在 SYS_CONFIG 里的名称</summary>
        public const string Name = "登录切换";

        /// <summary>平台行的租户编码占位值（与登录验证码开关、设备单点登录开关一致）</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>没有配置行时的默认值：关闭（登录页不显示身份切换按钮）</summary>
        public const bool DefaultEnabled = false;

        /// <summary>
        /// 读取平台行开关。调用方负责传入当前作用域的 <see cref="ISqlSugarClient"/>。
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
