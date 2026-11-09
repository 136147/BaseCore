using BaseCore.Base.Domain;
using BaseCore.DBCore.Model;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 设备单点登录开关（只有平台一行：SYS_CONFIG 的 sys.deviceLogin / PLATFORM）。
    /// </summary>
    /// <remarks>
    /// 为什么要可配置：这台设备只允许登录一个账户的规则一直都在（框架侧按设备 Cookie + 服务端指纹作废旧登录缓存），
    /// 但以前只写在代码里，没法关。现在挪到「平台管理 → 平台配置 → 设备单点登录」：
    /// 勾上＝同设备换账户登录时作废旧账户（旧界面弹窗回登录页）；取消＝平台账号与租户账号可以同时在这台设备上用。
    /// 默认（没有配置行）按开启处理，见 <see cref="DeviceSingleLoginSwitch.DefaultEnabled"/>。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "设备单点登录", Description = "一台设备只允许登录一个账户")]
    public class UiDeviceSingleLoginController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>读取开关：没有配置行时回显默认值（true），不补行</summary>
        [HttpPost]
        public async Task<UiDeviceSingleLoginDto> Load()
        {
            var row = await FindAsync();
            return new UiDeviceSingleLoginDto
            {
                DeviceSingleLogin = row is null ? DeviceSingleLoginSwitch.DefaultEnabled : ParseBool(row.Value),
                Scope = DeviceSingleLoginSwitch.PlatformScope,
                Code = DeviceSingleLoginSwitch.Code,
                Name = string.IsNullOrWhiteSpace(row?.Name) ? DeviceSingleLoginSwitch.Name : row!.Name!
            };
        }

        /// <summary>保存开关（写平台行）</summary>
        [HttpPost]
        public async Task<bool> Save(UiDeviceSingleLoginDto data)
        {
            await UpsertAsync(data?.DeviceSingleLogin == true);
            return true;
        }

        private async Task<SysConfig?> FindAsync() =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == DeviceSingleLoginSwitch.PlatformScope)
                .Where(x => x.Code == DeviceSingleLoginSwitch.Code)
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
                    Code = DeviceSingleLoginSwitch.Code,
                    Name = DeviceSingleLoginSwitch.Name,
                    Value = value,
                    Att1 = hint,
                    TenantId = DeviceSingleLoginSwitch.PlatformScope,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
                return;
            }

            row.Value = value;
            row.Name = string.IsNullOrWhiteSpace(row.Name) ? DeviceSingleLoginSwitch.Name : row.Name;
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
