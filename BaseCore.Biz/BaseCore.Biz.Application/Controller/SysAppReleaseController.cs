using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Http;
using System.ComponentModel.DataAnnotations;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// App 更新包与版本检查。
    /// <para>平台侧维护更新包（列表 / 详情 / 保存 / 删除 / 上传包体 / 发布下架）；</para>
    /// <para><see cref="Check"/> 是移动端匿名接口：客户端启动时上报自己的 version + buildNo，服务端回「是否有更新 / 是否强制 / 下载地址」。</para>
    /// </summary>
    /// <remarks>
    /// 控制器只做参数转交，统一响应由全局过滤器包成 <c>ApiRepData</c>（动作直接返回业务对象，不要自己包一层）。
    /// <para><see cref="Check"/> 必须保留 <c>[AllowAnonymous]</c>：老客户端还没有 token，不匿名就永远是 401。</para>
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "应用更新", Description = "App 更新包与版本检查")]
    public class SysAppReleaseController(ISysAppReleaseService SysAppReleaseService) : IDynamicApiController
    {
        /// <summary>更新包分页列表（平台 / 渠道 / 状态 / 关键字筛选）</summary>
        [HttpPost]
        public async Task<PagedRes<SysAppReleaseOutDto>> List(SysAppReleaseSearchDto data)
        {
            return await SysAppReleaseService.GetPageListAsync(data, false);
        }

        /// <summary>更新包详情</summary>
        [HttpPost]
        public async Task<SysAppReleaseOutDto> Load(IdRequest request)
        {
            return await SysAppReleaseService.GetByIdAsync(request.Id);
        }

        /// <summary>保存更新包（Id &gt; 0 走修改，否则新增）</summary>
        [HttpPost]
        public async Task<bool> Save(SysAppReleaseSaveDto data)
        {
            return data.Id > 0
                ? await SysAppReleaseService.UpdAsync(data)
                : await SysAppReleaseService.AddAsync(data);
        }

        /// <summary>删除更新包（软删；已发布的不能直接删）</summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysAppReleaseService.DelByIdsAsync(request.Ids);
        }

        /// <summary>上传更新包（multipart，只收 apk / ipa / zip / wgt，上限 300MB）</summary>
        /// <remarks>
        /// 只落 SYS_FILE 并算好 SHA256 / 大小，<b>不建业务行</b>：页面拿到 fileId 后随表单一起保存，
        /// 避免用户「选了文件没点保存」留下孤儿文件记录。
        /// </remarks>
        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<AppReleaseUploadResult> UploadPackage(
            [Required(ErrorMessage = "请选择要上传的更新包。")] IFormFile file,
            [FromForm] string? platform = null,
            [FromForm] string? channel = null,
            CancellationToken cancellationToken = default)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Err(400, "请选择要上传的更新包。");
            }

            await using var stream = file.OpenReadStream();
            return await SysAppReleaseService.UploadPackageAsync(
                stream,
                file.FileName,
                file.ContentType,
                file.Length,
                platform,
                channel,
                cancellationToken);
        }

        /// <summary>发布 / 下架更新包</summary>
        /// <remarks>发布时同平台同渠道旧的「已发布」记录自动改成已下架，保证只有一个当前版本。</remarks>
        [HttpPost]
        public async Task<bool> Publish(AppReleasePublishRequest request, CancellationToken cancellationToken = default)
        {
            return await SysAppReleaseService.PublishAsync(request, cancellationToken);
        }

        /// <summary>App 版本检查（<b>匿名</b>）</summary>
        /// <remarks>
        /// 入参：platform / channel / currentVersion / buildNo；返回：hasUpdate / forced / latestVersion /
        /// latestBuildNo / minSupportVersion / releaseNote / publishAt / downloadUrl / sha256 / sizeBytes / updateType。
        /// </remarks>
        [HttpPost]
        [AllowAnonymous]
        public async Task<AppVersionCheckResult> Check(AppVersionCheckReq request, CancellationToken cancellationToken = default)
        {
            return await SysAppReleaseService.CheckAsync(request, cancellationToken);
        }
    }
}
