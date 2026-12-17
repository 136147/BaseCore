using BaseCore.Files.Domain;
using BaseCore.Files.Model;
using BaseCore.Files.ViewModel;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace BaseCore.Files.Application
{
    /// <summary>
    /// 文件服务：上传、下载、访问地址
    /// </summary>
    [ApiDescriptionSettings("文件服务", Tag = "文件服务", Description = "文件上传、下载与访问地址")]
    public class FileController(IFileService FileService) : IDynamicApiController
    {
        /// <summary>
        /// 上传文件
        /// </summary>
        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<SysFileOutDto> Upload([Required] IFormFile file, [FromForm] FileUploadRequest? request = null, CancellationToken cancellationToken = default)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Oh("请选择要上传的文件");
            }

            await using var stream = file.OpenReadStream();
            return await FileService.UploadAsync(stream, file.FileName, file.ContentType, request?.BizType, request?.BizId, request?.IsPublic ?? false, request?.Provider, cancellationToken);
        }

        /// <summary>
        /// 下载文件（按 ID，返回附件）——统一 POST，前端不需要记动词
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Download(IdRequest request, CancellationToken cancellationToken = default)
        {
            var result = await FileService.DownloadAsync(request.Id, cancellationToken);
            if (result is null)
            {
                throw Oops.Oh("文件不存在");
            }

            var (stream, file) = result.Value;
            return new FileStreamResult(stream, file.ContentType ?? FileContentTypes.Default)
            {
                FileDownloadName = file.OriginalName,
            };
        }

        /// <summary>
        /// 流式读取（本地存储的访问地址会指向这里；公开文件允许匿名访问）
        /// <para>
        /// 唯一一个同时保留 GET 的接口，原因有两个，且都不可协商：
        /// 1) 写入数据库的 <c>SYS_FILE.Url</c> 就是 <c>/api/file/stream?fileKey=...</c>（<c>FileStorage:Local:PublicBaseUrl</c>），
        ///    历史数据全是这个地址，改成只允许 POST 会让已存的文件链接全部失效；
        /// 2) 浏览器 <c>&lt;img src&gt;</c> / <c>&lt;video src&gt;</c> 只能发 GET，预览场景发不出 POST。
        /// API 调用方依旧统一用 POST，两条路都能走。
        /// </para>
        /// </summary>
        [HttpPost]
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Stream([FromQuery] string fileKey, CancellationToken cancellationToken = default)
        {
            // 先取元数据做鉴权，再打开流：避免鉴权失败时流未释放导致文件被占用（Windows 下会删不掉）
            var file = await FileService.GetByFileKeyAsync(fileKey);
            if (file is null || file.Id == 0)
            {
                throw Oops.Err(StatusCodes.Status404NotFound, "文件不存在");
            }

            if (!file.IsPublic && App.User?.Identity?.IsAuthenticated != true)
            {
                throw Oops.Err(StatusCodes.Status401Unauthorized, "未认证或登录已失效，请重新登录");
            }

            var result = await FileService.DownloadAsync(file.Id, cancellationToken);
            if (result is null)
            {
                throw Oops.Err(StatusCodes.Status404NotFound, "文件不存在");
            }

            var (stream, _) = result.Value;
            return new FileStreamResult(stream, file.ContentType ?? FileContentTypes.Default);
        }

        /// <summary>
        /// 文件分页列表
        /// </summary>
        [HttpPost]
        public Task<PagedRes<SysFileOutDto>> List(SysFileSearchDto data)
        {
            return FileService.GetPageListAsync(data);
        }

        /// <summary>
        /// 获取文件详情
        /// </summary>
        [HttpPost]
        public Task<SysFileOutDto> Get(IdRequest request)
        {
            return FileService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 删除文件（软删元数据并删除存储对象）
        /// </summary>
        [HttpPost]
        public async Task<bool> Del(IdsRequest request)
        {
            if (request.Ids is null || request.Ids.Count == 0)
            {
                return false;
            }

            var ok = false;
            foreach (var id in request.Ids)
            {
                ok |= await FileService.DelByIdAsync(id);
            }

            return ok;
        }

        /// <summary>
        /// 获取访问地址（云存储返回预签名地址）
        /// </summary>
        [HttpPost]
        public Task<string> GetUrl(GetUrlRequest request)
        {
            return FileService.GetUrlAsync(request.Id, request.ExpireSeconds);
        }

        /// <summary>
        /// 报表/看板背景图专用的业务类型（SYS_FILE.BizType）。
        /// <para>
        /// 用它把背景图与其它业务文件分开：删旧图时只认这个标记，避免误删别的业务文件。
        /// </para>
        /// </summary>
        public const string ReportBackgroundBizType = "report-bg";

        /// <summary>
        /// 上传报表/看板背景图（报表工作台与画布设计器用）
        /// <para>
        /// 与通用 <c>Upload</c> 分开的两个理由：① 通用上传要 <c>file:upload</c>，报表制作者通常没有；
        /// ② 这里带 <c>oldFileId</c>，换图时把被替换的旧图一并删掉（用户要求「上传新的把旧的删掉」）。
        /// 落库一律 <c>BizType=report-bg</c>、<c>IsPublic=true</c>——背景要能被 <c>&lt;img&gt;</c> /
        /// <c>background-image</c> 直接引用，匿名分享的大屏也要能加载。
        /// </para>
        /// </summary>
        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<SysFileOutDto> UploadReportBackground([Required] IFormFile file, [FromForm] decimal? oldFileId = null, CancellationToken cancellationToken = default)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Oh("请选择要上传的背景图片");
            }

            if (!IsImageFile(file.ContentType, file.FileName))
            {
                throw Oops.Oh("背景图只支持图片文件（png / jpg / jpeg / webp / gif / bmp）");
            }

            await using var stream = file.OpenReadStream();
            var saved = await FileService.UploadAsync(
                stream,
                file.FileName,
                file.ContentType,
                ReportBackgroundBizType,
                null,
                true,
                null,
                cancellationToken);

            // 先传新的、再删旧的：新图失败时旧图还在，页面上不会出现空白背景
            if (oldFileId is > 0)
            {
                await TryDeleteReportBackgroundAsync(oldFileId.Value);
            }

            return saved;
        }

        /// <summary>
        /// 删除报表/看板背景图（把背景重置成「默认背景」时调用）：只删 <c>BizType=report-bg</c> 的文件
        /// </summary>
        [HttpPost]
        public Task<bool> DelReportBackground(IdRequest request)
        {
            return request.Id <= 0 ? Task.FromResult(false) : TryDeleteReportBackgroundAsync(request.Id);
        }

        /// <summary>
        /// 删背景图：确认业务类型后再删，删除失败不抛出（旧文件残留比让保存失败更可接受）
        /// </summary>
        private async Task<bool> TryDeleteReportBackgroundAsync(decimal fileId)
        {
            var file = await FileService.GetByIdAsync(fileId);
            if (file is null || !string.Equals(file.BizType, ReportBackgroundBizType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                return await FileService.DelByIdAsync(fileId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 是不是图片：优先看 Content-Type，其次看扩展名（有些浏览器传 octet-stream）
        /// </summary>
        private static bool IsImageFile(string? contentType, string? fileName)
        {
            if (!string.IsNullOrWhiteSpace(contentType)
                && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var ext = System.IO.Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp";
        }
    }
}
