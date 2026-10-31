using BaseCore.Files.Model;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using LogHelper;
using Mapster;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 文件服务：上传 / 下载 / 删除 / 访问地址
    /// 元数据落库（SYS_FILE），二进制交给 IFileStorageProvider
    /// </summary>
    public interface IFileService : IBaseServiceT<SysFile, SysFileSaveDto, SysFileOutDto, SysFileSearchDto>
    {
        /// <summary>
        /// 上传文件
        /// </summary>
        /// <param name="stream">文件内容</param>
        /// <param name="fileName">原始文件名（用于取扩展名与展示）</param>
        /// <param name="contentType">MIME，留空按扩展名推断</param>
        /// <param name="bizType">业务类型，会作为对象键前缀</param>
        /// <param name="bizId">业务主键</param>
        /// <param name="isPublic">是否允许匿名访问</param>
        /// <param name="provider">指定存储提供方，留空用配置默认值</param>
        Task<SysFileOutDto> UploadAsync(Stream stream, string fileName, string? contentType = null, string? bizType = null, string? bizId = null, bool isPublic = false, FileStorageProviderEnum? provider = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// 下载文件（返回内容流与元数据）
        /// </summary>
        Task<(Stream Stream, SysFileOutDto File)?> DownloadAsync(decimal id, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按对象键取文件（供公开访问的流接口使用，按 IsPublic 控制匿名访问）
        /// </summary>
        Task<(Stream Stream, SysFileOutDto File)?> DownloadByKeyAsync(string fileKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按对象键取元数据（不打开流；用于先做权限判断再决定是否读取内容）
        /// </summary>
        Task<SysFileOutDto?> GetByFileKeyAsync(string fileKey);

        /// <summary>
        /// 获取访问地址（本地提供方返回本服务流地址，云存储返回预签名地址）
        /// </summary>
        Task<string> GetUrlAsync(decimal id, int? expireSeconds = null);

        /// <summary>
        /// 修改文件描述信息（只允许改名称、业务归属与公开标记，不允许改对象键与存储提供方）
        /// </summary>
        Task<SysFileOutDto> UpdateInfoAsync(SysFileSaveDto data);

        /// <summary>
        /// 删除单个文件（软删元数据并删除存储对象）
        /// </summary>
        Task<bool> DelByIdAsync(decimal id);
    }

    /// <inheritdoc />
    public class FileService(IFileStorageProviderResolver ProviderResolver) : BaseServiceT<SysFile, SysFileSaveDto, SysFileOutDto, SysFileSearchDto>, IFileService, ITransient
    {
        /// <inheritdoc />
        public async Task<SysFileOutDto> UploadAsync(Stream stream, string fileName, string? contentType = null, string? bizType = null, string? bizId = null, bool isPublic = false, FileStorageProviderEnum? provider = null, CancellationToken cancellationToken = default)
        {
            if (stream is null || !stream.CanRead)
            {
                throw Oops.Oh("上传内容为空");
            }

            var originalName = NormalizeFileName(fileName);
            var extension = FileContentTypes.GetExtension(originalName);
            var options = FileStorageSetting.Current;

            // 扩展名白名单
            var allowed = options.AllowedExtensions;
            if (allowed is { Length: > 0 } && !allowed.Any(x => string.Equals((x ?? string.Empty).Trim().TrimStart('.'), extension.TrimStart('.'), StringComparison.OrdinalIgnoreCase)))
            {
                throw Oops.Oh($"不支持的文件类型：{extension}");
            }

            var maxBytes = options.MaxSizeMB > 0 ? (long)options.MaxSizeMB * 1024 * 1024 : long.MaxValue;

            // 先把流落到临时文件：既拿到长度（MinIO 需要），又同时算 SHA256，避免整块读进内存
            var tempPath = Path.Combine(Path.GetTempPath(), $"basecore-file-{Guid.NewGuid():N}.tmp");
            long size = 0;
            string sha256;

            try
            {
                using (var temp = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                using (var sha = SHA256.Create())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        size += read;
                        if (size > maxBytes)
                        {
                            throw Oops.Oh($"文件大小超过上限 {options.MaxSizeMB}MB");
                        }

                        await temp.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        sha.TransformBlock(buffer, 0, read, null, 0);
                    }

                    sha.TransformFinalBlock([], 0, 0);
                    sha256 = Convert.ToHexString(sha.Hash ?? []).ToLowerInvariant();
                }

                if (size <= 0)
                {
                    throw Oops.Oh("上传内容为空");
                }

                var fileProvider = ProviderResolver.Get(provider);
                var fileKey = BuildFileKey(bizType, extension);
                var mime = string.IsNullOrWhiteSpace(contentType) ? FileContentTypes.Get(extension) : contentType;

                FileStorageObject stored;
                using (var upload = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                {
                    stored = await fileProvider.PutAsync(upload, size, fileKey, mime, cancellationToken);
                }

                var saveDto = new SysFileSaveDto
                {
                    StorageProvider = fileProvider.ProviderType,
                    Bucket = stored.Bucket,
                    FileKey = stored.FileKey,
                    OriginalName = originalName,
                    Ext = extension,
                    ContentType = mime,
                    Size = size,
                    Sha256 = sha256,
                    Url = stored.Url,
                    BizType = bizType,
                    BizId = bizId,
                    IsPublic = isPublic,
                };

                var id = await AddRtIdAsync(saveDto);
                return await GetByIdAsync(id);
            }
            finally
            {
                TryDeleteTemp(tempPath);
            }
        }

        /// <inheritdoc />
        public async Task<(Stream Stream, SysFileOutDto File)?> DownloadAsync(decimal id, CancellationToken cancellationToken = default)
        {
            var file = await GetByIdAsync(id);
            if (file is null || file.Id == 0)
            {
                return null;
            }

            var content = await ProviderResolver.Get(file.StorageProvider).GetAsync(file.FileKey, cancellationToken);
            return content is null ? null : (content.Stream, file);
        }

        /// <inheritdoc />
        public async Task<(Stream Stream, SysFileOutDto File)?> DownloadByKeyAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            var file = await GetByFileKeyAsync(fileKey);
            if (file is null || file.Id == 0)
            {
                return null;
            }

            var content = await ProviderResolver.Get(file.StorageProvider).GetAsync(file.FileKey, cancellationToken);
            return content is null ? null : (content.Stream, file);
        }

        /// <inheritdoc />
        public async Task<SysFileOutDto?> GetByFileKeyAsync(string fileKey)
        {
            if (string.IsNullOrWhiteSpace(fileKey))
            {
                return null;
            }

            var entity = await Db.Queryable<SysFile>()
                .NotDel()
                .Where(x => x.FileKey == fileKey)
                .OrderByDescending(x => x.CreatedTime)
                .FirstAsync();

            return entity is null ? null : entity.Adapt<SysFileOutDto>();
        }

        /// <inheritdoc />
        public async Task<string> GetUrlAsync(decimal id, int? expireSeconds = null)
        {
            var file = await GetByIdAsync(id);
            if (file is null || file.Id == 0)
            {
                throw Oops.Oh("文件不存在");
            }

            return await ProviderResolver.Get(file.StorageProvider).GetUrlAsync(file.FileKey, expireSeconds);
        }

        /// <inheritdoc />
        public async Task<SysFileOutDto> UpdateInfoAsync(SysFileSaveDto data)
        {
            var file = await GetByIdAsync(data.Id);
            if (file is null || file.Id == 0)
            {
                throw Oops.Oh("文件不存在");
            }

            await Db.Updateable<SysFile>()
                .SetColumns(x => new SysFile
                {
                    OriginalName = string.IsNullOrWhiteSpace(data.OriginalName) ? file.OriginalName : data.OriginalName,
                    BizType = data.BizType,
                    BizId = data.BizId,
                    IsPublic = data.IsPublic,
                    UpdatedId = UserContextService.UserId,
                    UpdatedTime = DateTime.Now,
                })
                .Where(x => x.Id == data.Id)
                .ExecuteCommandAsync();

            return await GetByIdAsync(data.Id);
        }

        /// <inheritdoc />
        public override async Task<bool> DelByIdAsync(decimal id)
        {
            var file = await GetByIdAsync(id);
            if (file is null || file.Id == 0)
            {
                return false;
            }

            // 先删对象再软删元数据；对象删除失败不阻塞元数据删除（避免残留脏记录阻塞业务）
            try
            {
                await ProviderResolver.Get(file.StorageProvider).RemoveAsync(file.FileKey);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"删除文件对象失败：{file.FileKey}");
            }

            return await base.DelByIdAsync(id);
        }

        /// <summary>
        /// 分页：BaseSearch.QueryParams 之外，支持搜索 DTO 上的强类型字段
        /// </summary>
        public override async Task<PagedRes<SysFileOutDto>> GetPageListAsync(SysFileSearchDto data, bool withTenant = true)
        {
            var query = Db.Queryable<SysFile>()
                .NotDel()
                .WithTenant(withTenant)
                .WhereIF(!string.IsNullOrWhiteSpace(data.OriginalName), x => x.OriginalName.Contains(data.OriginalName!))
                .WhereIF(!string.IsNullOrWhiteSpace(data.BizType), x => x.BizType == data.BizType)
                .WhereIF(!string.IsNullOrWhiteSpace(data.BizId), x => x.BizId == data.BizId)
                .WhereIF(data.StorageProvider.HasValue && data.StorageProvider.Value != FileStorageProviderEnum.Unspecified, x => x.StorageProvider == data.StorageProvider!.Value)
                .WhereIF(data.StartTime.HasValue, x => x.CreatedTime >= data.StartTime!.Value)
                .WhereIF(data.EndTime.HasValue, x => x.CreatedTime <= data.EndTime!.Value);

            return await query
                .OrderByDescending(x => x.CreatedTime)
                .Select(x => new SysFileOutDto { Id = x.Id }, true)
                .ToPageListAsync(data);
        }

        /// <summary>
        /// 生成对象键：{bizType}/{yyyy}/{MM}/{dd}/{雪花ID}{扩展名}
        /// </summary>
        private static string BuildFileKey(string? bizType, string extension)
        {
            var prefix = string.IsNullOrWhiteSpace(bizType) ? "default" : bizType!.Trim().Trim('/');
            prefix = new string(prefix.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());

            var now = DateTime.Now;
            return $"{prefix}/{now:yyyy}/{now:MM}/{now:dd}/{Yitter.IdGenerator.YitIdHelper.NextId()}{extension}";
        }

        /// <summary>
        /// 只保留文件名本身，去掉客户端可能带来的路径
        /// </summary>
        private static string NormalizeFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw Oops.Oh("缺少文件名");
            }

            var name = fileName.Trim().Replace('\\', '/');
            var index = name.LastIndexOf('/');
            if (index >= 0)
            {
                name = name[(index + 1)..];
            }

            name = name.Trim();
            if (name.Length == 0 || name is "." or "..")
            {
                throw Oops.Oh("缺少文件名");
            }

            return name.Length > 256 ? name[..256] : name;
        }

        /// <summary>
        /// 删除临时文件
        /// </summary>
        private static void TryDeleteTemp(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 临时文件清理失败不影响主流程，交给系统临时目录自行回收
            }
        }
    }
}
