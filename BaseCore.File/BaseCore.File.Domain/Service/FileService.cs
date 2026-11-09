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
                LogSaveHelper.LogSaveError(ex, $"[降级] 删除文件对象失败：{file.FileKey}");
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
        /// 生成对象键：{租户}/{bizType}/{yyyyMMdd}/{雪花ID}{随机尾}{扩展名}
        /// <para>
        /// 1) 为什么带租户段：一个桶是「平台 + 所有租户」共用的，以前键里没有租户，
        ///    不同租户的文件混在同一批目录下，没法按租户清理/迁移/计费，出问题时也分不清归属。
        ///    租户段取「数据归属租户」（<see cref="HttpContextHelper.DataTenantId"/>，平台基础数据页带
        ///    X-Act-Tenant 时是模板租户），与 SYS_FILE.TENANTID 落的是同一个租户，两边对得上；
        ///    没有租户上下文（后台任务、启动期）落 shared，避免所有未知来源挤进某个真实租户名下。
        /// 2) 为什么日期只留一级：yyyy/MM/dd 三层在对象存储里既不会让列举更快，
        ///    又得多点三级才看到文件；一个 yyyyMMdd 足够按天归档。
        /// 3) 为什么不会重名：末段是雪花 ID（不用原始文件名）+ 5 位随机尾，再加租户段，
        ///    两个租户上传同名文件得到的是两个互不覆盖的对象；历史对象的键仍存在
        ///    SYS_FILE.FILEKEY 里，按库里的键读/删，所以老数据不用迁移。
        /// </para>
        /// </summary>
        private static string BuildFileKey(string? bizType, string extension)
        {
            var tenant = BuildKeySegment(HttpContextHelper.DataTenantId, "shared", 32);
            var prefix = BuildKeySegment(bizType, "default", 64);

            var now = DateTime.Now;
            return $"{tenant}/{prefix}/{now:yyyyMMdd}/{Yitter.IdGenerator.YitIdHelper.NextId()}{RandomKeySuffix()}{extension}";
        }

        /// <summary>
        /// 对象键末段的随机尾（5 位 36 进制）
        /// <para>
        /// 雪花 ID 已经能保证单实例内不重复；但 MinIO 的 PutObject 是「同名静默覆盖」，
        /// 多实例部署若 WorkerId 撞了（配置没区分、或从 MAC 哈希到了同一个值），
        /// 就会悄悄覆盖别人的对象。加一段随机值把这条路径彻底堵死，代价只有 5 个字符。
        /// </para>
        /// </summary>
        private static string RandomKeySuffix()
        {
            const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
            var value = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0) % 60466176u; // 36^5

            var chars = new char[5];
            for (var i = chars.Length - 1; i >= 0; i--)
            {
                chars[i] = alphabet[(int)(value % 36)];
                value /= 36;
            }

            return new string(chars);
        }

        /// <summary>
        /// 把一段标识安全化成对象键里的一段：只保留字母数字与 - _ .，其它换下划线。
        /// 空值用兜底值，避免出现 <c>//</c> 这种空目录段（MinIO 允许，但列目录时会多一层空名）。
        /// </summary>
        private static string BuildKeySegment(string? value, string fallback, int maxLength)
        {
            var raw = (value ?? string.Empty).Trim().Trim('/');
            if (raw.Length == 0)
            {
                return fallback;
            }

            var safe = new string(raw.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray()).Trim('.');

            if (safe.Length == 0)
            {
                return fallback;
            }

            return safe.Length > maxLength ? safe[..maxLength] : safe;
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
