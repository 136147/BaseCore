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
        public async Task<SysFileOutDto> Upload([Required] IFormFile file, [FromQuery] string? bizType = null, [FromQuery] string? bizId = null, [FromQuery] bool isPublic = false, [FromQuery] FileStorageProviderEnum? provider = null, CancellationToken cancellationToken = default)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Oh("请选择要上传的文件");
            }

            await using var stream = file.OpenReadStream();
            return await FileService.UploadAsync(stream, file.FileName, file.ContentType, bizType, bizId, isPublic, provider, cancellationToken);
        }

        /// <summary>
        /// 下载文件（按 ID，返回附件）
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Download(decimal id, CancellationToken cancellationToken = default)
        {
            var result = await FileService.DownloadAsync(id, cancellationToken);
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
        /// </summary>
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
        [HttpGet]
        public Task<SysFileOutDto> Get(decimal id)
        {
            return FileService.GetByIdAsync(id);
        }

        /// <summary>
        /// 删除文件（软删元数据并删除存储对象）
        /// </summary>
        [HttpPost]
        public async Task<bool> Del(List<decimal> ids)
        {
            if (ids is null || ids.Count == 0)
            {
                return false;
            }

            var ok = false;
            foreach (var id in ids)
            {
                ok |= await FileService.DelByIdAsync(id);
            }

            return ok;
        }

        /// <summary>
        /// 获取访问地址（云存储返回预签名地址）
        /// </summary>
        [HttpGet]
        public Task<string> GetUrl(decimal id, [FromQuery] int? expireSeconds = null)
        {
            return FileService.GetUrlAsync(id, expireSeconds);
        }
    }
}
