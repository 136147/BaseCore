using BaseCore.Base.Domain;
using BaseCore.DBCore.Model;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 登录页身份切换开关（只有平台一行：SYS_CONFIG 的 sys.loginSwitch / PLATFORM）。
    /// </summary>
    /// <remarks>
    /// 控制登录卡右上角「平台管理登录 / 租户用户登录」互跳按钮的显隐。
    /// 默认（没有配置行）不显示，见 <see cref="LoginSwitchSetting.DefaultEnabled"/>：
    /// 对外主入口不把平台管理登录摆给所有租户用户看，需要时由平台管理员在「平台配置 → 登录切换」打开。
    /// <see cref="Resolve"/> 是登录页的匿名读取（登录还没拿到身份，也读不到权限码）。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "登录切换", Description = "登录页身份切换按钮开关")]
    public class UiLoginSwitchController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>读取开关：没有配置行时回显默认值（false），不补行</summary>
        [HttpPost]
        public async Task<UiLoginSwitchDto> Load()
        {
            var row = await FindAsync();
            return new UiLoginSwitchDto
            {
                LoginSwitch = row is null ? LoginSwitchSetting.DefaultEnabled : ParseBool(row.Value),
                Scope = LoginSwitchSetting.PlatformScope,
                Code = LoginSwitchSetting.Code,
                Name = string.IsNullOrWhiteSpace(row?.Name) ? LoginSwitchSetting.Name : row!.Name!
            };
        }

        /// <summary>保存开关（写平台行）</summary>
        [HttpPost]
        public async Task<bool> Save(UiLoginSwitchDto data)
        {
            await UpsertAsync(data?.LoginSwitch == true);
            return true;
        }

        /// <summary>
        /// 登录页用的只读解析：匿名可调，只回一个布尔（平台级开关，没有租户参数）。
        /// 取值优先级：平台行 → 默认 false。
        /// </summary>
        [HttpPost]
        [AllowAnonymous]
        public async Task<UiLoginSwitchDto> Resolve()
        {
            var enabled = await LoginSwitchSetting.IsEnabledAsync(Db);
            return new UiLoginSwitchDto
            {
                LoginSwitch = enabled,
                Scope = LoginSwitchSetting.PlatformScope,
                Code = LoginSwitchSetting.Code,
                Name = LoginSwitchSetting.Name
            };
        }

        private async Task<SysConfig?> FindAsync() =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == LoginSwitchSetting.PlatformScope)
                .Where(x => x.Code == LoginSwitchSetting.Code)
                .FirstAsync();

        private async Task UpsertAsync(bool enabled)
        {
            var value = enabled ? "true" : "false";
            var row = await FindAsync();
            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;
            var hint = enabled ? "已开启" : "已关闭";

            if (row is null)
            {
                await Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = LoginSwitchSetting.Code,
                    Name = LoginSwitchSetting.Name,
                    Value = value,
                    Att1 = hint,
                    TenantId = LoginSwitchSetting.PlatformScope,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
                return;
            }

            row.Value = value;
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? LoginSwitchSetting.Name : row.Name;
            row.Att1 = hint;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await Db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.Att1, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        private static bool ParseBool(string? value) =>
            bool.TryParse(value, out var parsed) && parsed;
    }
}
