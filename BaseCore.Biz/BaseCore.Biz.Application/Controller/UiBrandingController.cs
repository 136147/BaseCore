using BaseCore.DBCore.Model;
using BaseCore.Files.Domain;
using BaseCore.Files.Model;
using Furion.FriendlyException;
using LogHelper;
using Microsoft.AspNetCore.Http;
using SqlSugar;
using System.ComponentModel.DataAnnotations;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Application.Controller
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
    public class UiBrandingController(ISqlSugarClient Db, IFileService FileService) : IDynamicApiController
    {
        /// <summary>品牌配置的分组名（历史常量，保留给外部引用）</summary>
        public const string BrandingGroup = "界面";

        /// <summary>Logo 允许的扩展名（与头像一致，另加矢量图 svg）</summary>
        private static readonly string[] LogoExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg"];

        /// <summary>Logo 文件大小上限（2MB）</summary>
        private const long LogoMaxBytes = 2L * 1024 * 1024;

        /// <summary>Logo 文件在 SYS_FILE 里的业务类型</summary>
        private const string LogoBizType = "brand-logo";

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
                HomePath = branding.TryGetValue(UiBrandingCodes.HomePath, out var homePath) && !string.IsNullOrWhiteSpace(homePath)
                    ? homePath
                    : null,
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
            // DataTenantId：平台管理员在「基础数据 · 租户配置（模板 BASEDATA）」页时解析成模板租户，
            // 租户用户没有 ActTenantId 时就是自己的租户编码，两者都写/读同一行。
            var tenantCode = HttpContextHelper.DataTenantId;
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
                HomePath = branding.TryGetValue(UiBrandingCodes.HomePath, out var homePath) && !string.IsNullOrWhiteSpace(homePath)
                    ? homePath
                    : null,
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
            var tenantCode = HttpContextHelper.DataTenantId;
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

            // 默认打开菜单页签：空串 = 首页；只接受站内路径（防把 http(s):// 之类外链写进跳转）
            var homePath = TrimTo(data.HomePath, 300) ?? string.Empty;
            if (homePath.Length > 0 && !homePath.StartsWith('/'))
            {
                throw Oops.Err(400, "默认打开菜单页签必须是站内路径（以 / 开头）");
            }

            var oldLogo = existing?.Logo;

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
                    HomePath = homePath,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                }).ExecuteCommandAsync();
            }
            else
            {
                existing.Scope = scope;
                existing.TenantId = tenantCode;
                existing.Title = title;
                existing.Logo = logo;
                existing.Footer = footer;
                existing.PrimaryColor = primaryColor;
                existing.HomePath = homePath;
                existing.UpdatedId = userId;
                existing.UpdatedTime = now;
                existing.IsDeleted = false;

                await Db.Updateable(existing).ExecuteCommandAsync();
            }

            // 保存时替换掉了 Logo：把上一张删掉，避免 SYS_FILE 与磁盘同时堆积孤儿文件
            await DeleteManagedLogoAsync(oldLogo, logo);
        }

        /// <summary>
        /// 上传平台 Logo 并立刻写入品牌表（平台配置 · 界面品牌页用）
        /// </summary>
        /// <remarks>
        /// 参考头像上传的做法：文件落 SYS_FILE（BizType = brand-logo，公开可读，登录页要能显示），
        /// 然后把地址写进 SYS_BRANDING.Logo，并删除被替换掉的旧文件。
        /// 平台/租户各占一个动作：动作参数只允许 <c>IFormFile</c> 与 <c>CancellationToken</c>，
        /// 带 <c>string scope</c> 会被 Furion 当成路由段（<c>/UploadLogo/{scope}</c>），前端还得记参数位置。
        /// </remarks>
        [HttpPost]
        public Task<string> UploadLogo([Required] IFormFile file, CancellationToken cancellationToken = default)
        {
            if (!HttpContextHelper.IsPlatformUser)
            {
                throw Oops.Err(403, "只有平台管理员可以上传平台 Logo");
            }

            return UploadLogoCoreAsync(BrandingScope.Platform, BrandingScope.PlatformTenantCode, file, cancellationToken);
        }

        /// <summary>
        /// 上传租户 Logo 并立刻写入本租户的品牌行（租户配置 · 界面品牌页用）
        /// </summary>
        /// <remarks>
        /// 租户编码取 <see cref="HttpContextHelper.DataTenantId"/>：平台管理员在「基础数据 → 租户配置（模板）」
        /// 页上传时落模板租户（BASEDATA）行；租户管理员上传时落自己那一行。
        /// </remarks>
        [HttpPost]
        public Task<string> UploadTenantLogo([Required] IFormFile file, CancellationToken cancellationToken = default)
        {
            var tenantCode = HttpContextHelper.DataTenantId;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                throw Oops.Err(403, "当前登录身份没有租户信息，无法上传租户 Logo");
            }

            return UploadLogoCoreAsync(BrandingScope.Tenant, tenantCode!, file, cancellationToken);
        }

        /// <summary>
        /// 清空平台 Logo（回到「名称前两个字」图标），并删掉已上传的 Logo 文件
        /// </summary>
        [HttpPost]
        public Task<bool> ResetLogo(CancellationToken cancellationToken = default)
        {
            if (!HttpContextHelper.IsPlatformUser)
            {
                throw Oops.Err(403, "只有平台管理员可以重置平台 Logo");
            }

            return ResetLogoCoreAsync(BrandingScope.Platform, BrandingScope.PlatformTenantCode, cancellationToken);
        }

        /// <summary>
        /// 清空本租户 Logo（回到「名称前两个字」图标），并删掉已上传的 Logo 文件
        /// </summary>
        [HttpPost]
        public Task<bool> ResetTenantLogo(CancellationToken cancellationToken = default)
        {
            var tenantCode = HttpContextHelper.DataTenantId;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                throw Oops.Err(403, "当前登录身份没有租户信息，无法重置租户 Logo");
            }

            return ResetLogoCoreAsync(BrandingScope.Tenant, tenantCode!, cancellationToken);
        }

        /// <summary>
        /// Logo 重置的公共实现：清空 SYS_BRANDING.Logo → 删旧文件 → 通知外壳刷新由前端负责
        /// </summary>
        private async Task<bool> ResetLogoCoreAsync(int rowScope, string tenantCode, CancellationToken cancellationToken)
        {
            var existing = await Db.Queryable<SysBranding>()
                .ForPlatform()
                .Where(x => x.Scope == rowScope)
                .Where(x => x.TenantId == tenantCode)
                .FirstAsync();

            var oldLogo = existing?.Logo;
            if (existing is null || string.IsNullOrWhiteSpace(oldLogo))
            {
                return true;
            }

            existing.Logo = string.Empty;
            existing.UpdatedId = HttpContextHelper.UserId;
            existing.UpdatedTime = DateTime.Now;
            await Db.Updateable(existing).ExecuteCommandAsync();

            await DeleteManagedLogoAsync(oldLogo, null);

            return true;
        }

        /// <summary>
        /// Logo 上传的公共实现：校验 → 落 SYS_FILE → 写 SYS_BRANDING.Logo → 删旧文件
        /// </summary>
        private async Task<string> UploadLogoCoreAsync(int rowScope, string tenantCode, IFormFile file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Err(400, "请选择要上传的 Logo 文件");
            }

            if (file.Length > LogoMaxBytes)
            {
                throw Oops.Err(400, "Logo 文件不能超过 2MB");
            }

            var extension = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(extension) || Array.IndexOf(LogoExtensions, extension) < 0)
            {
                throw Oops.Err(400, "Logo 只支持 png / jpg / jpeg / gif / webp / bmp / svg 图片");
            }

            var existing = await Db.Queryable<SysBranding>()
                .ForPlatform()
                .Where(x => x.Scope == rowScope)
                .Where(x => x.TenantId == tenantCode)
                .FirstAsync();
            var oldLogo = existing?.Logo;

            string url;
            await using (var stream = file.OpenReadStream())
            {
                var uploaded = await FileService.UploadAsync(stream, file.FileName, file.ContentType, LogoBizType, tenantCode, true, FileStorageProviderEnum.Local, cancellationToken);
                url = TrimTo(uploaded?.Url, 500) ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                throw Oops.Err(500, "Logo 上传失败：没有拿到文件访问地址");
            }

            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;

            if (existing is null)
            {
                // 只有 Logo、还没保存过品牌：先落一行，名称用默认值占位（保存品牌页时会被覆盖）
                await Db.Insertable(new SysBranding
                {
                    Id = YitIdHelper.NextId(),
                    Scope = rowScope,
                    TenantId = tenantCode,
                    OrgId = 1,
                    Title = string.IsNullOrWhiteSpace(AppSettingsConfigHelper.UiTitle) ? "BaseCore 管理后台" : AppSettingsConfigHelper.UiTitle,
                    Logo = url,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                }).ExecuteCommandAsync();
            }
            else
            {
                existing.Logo = url;
                existing.UpdatedId = userId;
                existing.UpdatedTime = now;
                existing.IsDeleted = false;
                await Db.Updateable(existing).ExecuteCommandAsync();
            }

            await DeleteManagedLogoAsync(oldLogo, url);

            return url;
        }

        /// <summary>
        /// 删除被替换掉的旧 Logo 文件（只删本系统上传、登记在 SYS_FILE 的；手填外部地址不碰）
        /// </summary>
        private async Task DeleteManagedLogoAsync(string? oldUrl, string? newUrl)
        {
            if (string.IsNullOrWhiteSpace(oldUrl) || string.Equals(oldUrl, newUrl, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                var file = await Db.Queryable<SysFile>()
                    .ForPlatform()
                    .Where(x => x.Url == oldUrl && x.BizType == LogoBizType)
                    .OrderByDescending(x => x.CreatedTime)
                    .FirstAsync();

                if (file is not null)
                {
                    await FileService.DelByIdAsync(file.Id);
                }
            }
            catch (Exception ex)
            {
                // 旧文件清理失败不影响本次保存（最多留一个孤儿文件）
                LogSaveHelper.LogSaveError(ex, "[降级] 删除旧品牌 Logo 文件失败：" + oldUrl);
            }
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
