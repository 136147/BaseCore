using BaseCore.DBCore.Model;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 打印预览开关（平台一行 + 每个租户一行，存在 SYS_CONFIG 的 <c>sys.printPreview</c> 行）。
    /// </summary>
    /// <remarks>
    /// <para>打开（默认）：打印服务的「预览打印」先渲染并弹预览界面，用户确认后再调浏览器打印。</para>
    /// <para>关闭：不再弹预览界面，取到模板正文后直接调起浏览器打印对话框——适合快递面单这类
    /// 「参数固定、每次都要马上出纸」的场景。</para>
    /// <para>取值优先级：本作用域行 → 平台行 → 默认开启。打印服务页面（BaseCore.PrintHost 的
    /// <c>/api/print/info</c>）会代理调用 <see cref="Load"/> 读这个值，所以 <c>UiPrintSetting.Load</c>
    /// 在 <c>JwtHandler.SelfServiceActions</c> 里登记为免权限码（所有登录用户都要能打印）。</para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "打印设置", Description = "打印预览开关")]
    public class UiPrintSettingController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>打印预览开关在 SYS_CONFIG 里的编码</summary>
        public const string PrintPreviewCode = RuntimeSettingHelper.PrintPreviewCode;

        /// <summary>打印预览开关在 SYS_CONFIG 里的名称</summary>
        public const string PrintPreviewName = RuntimeSettingHelper.PrintPreviewName;

        /// <summary>平台行的租户编码占位值</summary>
        public const string PlatformScope = RuntimeSettingHelper.PlatformScope;

        /// <summary>
        /// 读取当前作用域的开关；本作用域没有配置行时不补行，只把继承来的值回显出来
        /// （<see cref="UiPrintSettingDto.Inherited"/> = true 表示「跟随上级」）。
        /// </summary>
        [HttpPost]
        public async Task<UiPrintSettingDto> Load()
        {
            var scope = CurrentScope();
            var own = await FindAsync(scope);
            var platform = string.Equals(scope, PlatformScope, StringComparison.Ordinal)
                ? null
                : await FindAsync(PlatformScope);

            var inherited = own is null;
            var enabled = own is not null
                ? ParseBool(own.Value)
                : platform is not null
                    ? ParseBool(platform.Value)
                    : true;

            return new UiPrintSettingDto
            {
                PrintPreview = enabled,
                Inherited = inherited,
                Scope = scope,
                Code = PrintPreviewCode,
                Name = string.IsNullOrWhiteSpace(own?.Name) ? PrintPreviewName : own!.Name!
            };
        }

        /// <summary>
        /// 保存当前作用域的开关（租户管理员改自己租户的，平台管理员改平台默认 / 模板租户 BASEDATA 的）
        /// </summary>
        [HttpPost]
        public async Task<bool> Save(UiPrintSettingDto data)
        {
            await UpsertAsync(CurrentScope(), data?.PrintPreview != false);
            return true;
        }

        /// <summary>
        /// 当前作用域：平台身份是 PLATFORM（平台「基础数据 → 租户配置」带 X-Act-Tenant 时是模板租户 BASEDATA），
        /// 租户身份固定本租户。与 <c>UiRecycleController.CurrentScope</c> 同一口径。
        /// </summary>
        private static string CurrentScope()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                var tenantCode = HttpContextHelper.TenantId;
                return string.IsNullOrWhiteSpace(tenantCode) ? PlatformScope : tenantCode!;
            }

            var actTenant = HttpContextHelper.ActTenantId;
            return string.IsNullOrWhiteSpace(actTenant) ? PlatformScope : actTenant!;
        }

        private async Task<SysConfig?> FindAsync(string scope) =>
            await Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == PrintPreviewCode)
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
                    Code = PrintPreviewCode,
                    Name = PrintPreviewName,
                    Value = value,
                    Att1 = hint,
                    TenantId = scope,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
            }
            else
            {
                row.Value = value;
                row.Name = string.IsNullOrWhiteSpace(row.Name) ? PrintPreviewName : row.Name;
                row.Att1 = hint;
                row.IsDeleted = false;
                row.UpdatedId = userId;
                row.UpdatedTime = now;
                await Db.Updateable(row)
                    .UpdateColumns(x => new { x.Value, x.Name, x.Att1, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                    .ExecuteCommandAsync();
            }

            // 30 秒缓存要立刻失效，否则刚关掉开关打印页还按旧值弹预览
            RuntimeSettingHelper.Invalidate();
        }

        private static bool ParseBool(string? value) =>
            !string.IsNullOrWhiteSpace(value)
            && value.Trim().ToLowerInvariant() is not ("0" or "false" or "no" or "off" or "否" or "关");
    }
}
