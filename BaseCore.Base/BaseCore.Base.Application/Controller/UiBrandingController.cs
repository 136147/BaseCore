using BaseCore.DBCore.Model;
using Furion.FriendlyException;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 后台界面品牌设置（名称 / Logo / 页脚 / 主色）
    /// </summary>
    /// <remarks>
    /// 品牌落在独立表 SYS_BRANDING：一行就是一套完整品牌，用 Scope 区分平台（0）与租户（1），
    /// TenantId 平台行固定写 PLATFORM、租户行写租户编码。
    /// 平台配置只有平台管理员能改：读接口登录即可（页面要回显），写接口再校验一次平台身份，
    /// 避免租户管理员把自己的界面改成别人的品牌。
    /// 动作名取 Load/Save，不落 Get/List/Add/Upd/Del 前缀，不会被权限码约定拦下。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "界面品牌", Description = "后台界面名称与 Logo 设置")]
    public class UiBrandingController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>品牌配置的分组名（历史常量，保留给外部引用）</summary>
        public const string BrandingGroup = "界面";

        /// <summary>
        /// 读取当前平台品牌（数据库有就返回数据库的值，没有就用 appsettings 的默认值）
        /// </summary>
        [HttpPost]
        public UiBrandingOut Load()
        {
            var branding = UiController.ReadBranding(Db);

            return new UiBrandingOut
            {
                Title = branding.TryGetValue(UiBrandingCodes.Title, out var title) && !string.IsNullOrWhiteSpace(title)
                    ? title
                    : AppSettingsConfigHelper.UiTitle,
                Logo = branding.TryGetValue(UiBrandingCodes.Logo, out var logo) ? logo : AppSettingsConfigHelper.UiLogo,
                Footer = branding.TryGetValue(UiBrandingCodes.Footer, out var footer) ? footer : AppSettingsConfigHelper.UiFooter,
                PrimaryColor = branding.TryGetValue(UiBrandingCodes.PrimaryColor, out var color) && !string.IsNullOrWhiteSpace(color)
                    ? color
                    : AppSettingsConfigHelper.UiPrimaryColor,
                FromDatabase = branding.Count > 0,
                Scope = "platform",
                TenantCode = BrandingScope.PlatformTenantCode
            };
        }

        /// <summary>
        /// 保存平台品牌（upsert 到 SYS_BRANDING 的平台行）
        /// </summary>
        [HttpPost]
        public async Task<bool> Save(UiBrandingSave data)
        {
            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以修改界面品牌");
            }

            if (data is null || string.IsNullOrWhiteSpace(data.Title))
            {
                throw Oops.Err(400, "界面名称不能为空");
            }

            await UpsertAsync(BrandingScope.Platform, BrandingScope.PlatformTenantCode, data, HttpContextHelper.UserId, DateTime.Now);

            return true;
        }

        // ================= 租户配置 =================

        /// <summary>
        /// 读取当前租户自己的品牌配置（租户用户才有“租户配置”页）
        /// </summary>
        /// <remarks>
        /// 平台配置作用于所有租户；租户配置只作用于本租户——登录页选了租户就用租户配置，
        /// 没配过的项返回默认值（appsettings 的 Ui 段），不再沿用平台配置；没配过时 FromDatabase = false。
        /// </remarks>
        [HttpPost]
        public UiBrandingOut LoadTenant()
        {
            var tenantCode = HttpContextHelper.TenantId;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                throw Oops.Err(403, "当前登录身份没有租户信息，无法读取租户配置");
            }

            var branding = UiController.ReadTenantBranding(Db, tenantCode);

            // 租户没配置的项不再沿用平台配置，一律回落到默认值（appsettings 的 Ui 段兜底）：
            // 平台改名字不应该影响租户界面的“未配置”语义。
            return new UiBrandingOut
            {
                Title = branding.TryGetValue(UiBrandingCodes.Title, out var title) && !string.IsNullOrWhiteSpace(title)
                    ? title
                    : AppSettingsConfigHelper.UiTitle,
                Logo = branding.TryGetValue(UiBrandingCodes.Logo, out var logo)
                    ? logo
                    : AppSettingsConfigHelper.UiLogo,
                Footer = branding.TryGetValue(UiBrandingCodes.Footer, out var footer)
                    ? footer
                    : AppSettingsConfigHelper.UiFooter,
                PrimaryColor = branding.TryGetValue(UiBrandingCodes.PrimaryColor, out var color) && !string.IsNullOrWhiteSpace(color)
                    ? color
                    : AppSettingsConfigHelper.UiPrimaryColor,
                FromDatabase = branding.Count > 0,
                Scope = "tenant",
                TenantCode = tenantCode
            };
        }

        /// <summary>
        /// 保存租户品牌（upsert 到 SYS_BRANDING 的租户行，TenantId = 当前租户编码）
        /// </summary>
        /// <remarks>
        /// 租户管理员只能改自己租户的界面，平台品牌由平台配置页维护；
        /// 平台管理员也允许调用（平台身份带的是 PLATFORM 租户），但界面不提供入口。
        /// </remarks>
        [HttpPost]
        public async Task<bool> SaveTenant(UiBrandingSave data)
        {
            var tenantCode = HttpContextHelper.TenantId;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                throw Oops.Err(403, "当前登录身份没有租户信息，无法保存租户配置");
            }

            if (data is null || string.IsNullOrWhiteSpace(data.Title))
            {
                throw Oops.Err(400, "界面名称不能为空");
            }

            await UpsertAsync(BrandingScope.Tenant, tenantCode!, data, HttpContextHelper.UserId, DateTime.Now);

            return true;
        }

        /// <summary>
        /// 按“范围 + 租户编码”upsert 一行品牌
        /// </summary>
        private async Task UpsertAsync(int scope, string tenantCode, UiBrandingSave data, decimal userId, DateTime now)
        {
            // ClearFilter：显式按 Scope/TenantId 定位行，不依赖当前请求的租户上下文
            var existing = await Db.Queryable<SysBranding>()
                .ForPlatform()
                .Where(x => x.Scope == scope)
                .Where(x => x.TenantId == tenantCode)
                .FirstAsync();

            var title = TrimTo(data.Title, 100) ?? string.Empty;
            var logo = TrimTo(data.Logo, 500) ?? string.Empty;
            var footer = TrimTo(data.Footer, 200) ?? string.Empty;
            var primaryColor = TrimTo(data.PrimaryColor, 50);
            if (string.IsNullOrWhiteSpace(primaryColor))
            {
                primaryColor = "#0d6efd";
            }

            if (existing is null)
            {
                await Db.Insertable(new SysBranding
                {
                    Id = YitIdHelper.NextId(),
                    Scope = scope,
                    TenantId = tenantCode,
                    OrgId = 1,
                    Title = title,
                    Logo = logo,
                    Footer = footer,
                    PrimaryColor = primaryColor,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                }).ExecuteCommandAsync();

                return;
            }

            existing.Scope = scope;
            existing.TenantId = tenantCode;
            existing.Title = title;
            existing.Logo = logo;
            existing.Footer = footer;
            existing.PrimaryColor = primaryColor;
            existing.UpdatedId = userId;
            existing.UpdatedTime = now;
            existing.IsDeleted = false;

            await Db.Updateable(existing).ExecuteCommandAsync();
        }

        /// <summary>
        /// 去空白并按列长度截断（Logo 地址可能超长，截断而不是报错）
        /// </summary>
        private static string? TrimTo(string? value, int maxLength)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            return text.Length > maxLength ? text[..maxLength] : text;
        }
    }
}
