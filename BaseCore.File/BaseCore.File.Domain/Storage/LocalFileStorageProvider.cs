using BaseCore.Files.Model;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 本地磁盘存储提供方：文件落在 Local.RootPath 下（相对路径以程序目录为基准）
    /// 适合开发环境与单机部署；多实例部署请改用 MinIO / OSS 等对象存储
    /// </summary>
    public class LocalFileStorageProvider : IFileStorageProvider, ISingleton
    {
        /// <inheritdoc />
        public FileStorageProviderEnum ProviderType => FileStorageProviderEnum.Local;

        /// <summary>
        /// 根目录绝对路径
        /// </summary>
        private static string RootPath
        {
            get
            {
                var rootPath = FileStorageSetting.Current.Local.RootPath;
                if (string.IsNullOrWhiteSpace(rootPath))
                {
                    rootPath = "Data/Files";
                }

                return Path.IsPathRooted(rootPath)
                    ? Path.GetFullPath(rootPath)
                    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, rootPath));
            }
        }

        /// <inheritdoc />
        public async Task<FileStorageObject> PutAsync(Stream stream, long length, string fileKey, string? contentType, CancellationToken cancellationToken = default)
        {
            var fullPath = ResolveFullPath(fileKey);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using (var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await stream.CopyToAsync(fileStream, cancellationToken);
            }

            var url = await GetUrlAsync(fileKey);
            return new FileStorageObject(fileKey, null, url, length);
        }

        /// <inheritdoc />
        public Task<FileStorageContent?> GetAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            var fullPath = ResolveFullPath(fileKey);
            if (!File.Exists(fullPath))
            {
                return Task.FromResult<FileStorageContent?>(null);
            }

            var fileInfo = new FileInfo(fullPath);
            var contentType = FileContentTypes.Get(Path.GetExtension(fullPath));
            var result = new FileStorageContent(
                new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true),
                contentType,
                fileInfo.Length);

            return Task.FromResult<FileStorageContent?>(result);
        }

        /// <inheritdoc />
        public Task<bool> RemoveAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            var fullPath = ResolveFullPath(fileKey);
            if (!File.Exists(fullPath))
            {
                return Task.FromResult(true);
            }

            File.Delete(fullPath);
            return Task.FromResult(true);
        }

        /// <inheritdoc />
        public Task<bool> ExistsAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(File.Exists(ResolveFullPath(fileKey)));
        }

        /// <inheritdoc />
        public Task<string> GetUrlAsync(string fileKey, int? expireSeconds = null)
        {
            var baseUrl = FileStorageSetting.Current.Local.PublicBaseUrl;
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                baseUrl = "/api/file/stream";
            }

            // 由 /api/file/stream 接口按 fileKey 流式输出（不经静态文件中间件，便于做公开/私有校验）
            var url = $"{baseUrl.TrimEnd('/')}?fileKey={Uri.EscapeDataString(SanitizeKey(fileKey))}";
            return Task.FromResult(url);
        }

        /// <summary>
        /// 把相对键解析成绝对路径，并阻止 ../ 越权访问
        /// </summary>
        private static string ResolveFullPath(string fileKey)
        {
            var root = RootPath;
            var fullPath = Path.GetFullPath(Path.Combine(root, SanitizeKey(fileKey).Replace('/', Path.DirectorySeparatorChar)));

            var normalizedRoot = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw Oops.Oh("非法的文件路径");
            }

            return fullPath;
        }

        /// <summary>
        /// 规整相对键：去掉盘符/前导斜杠，拒绝上跳
        /// </summary>
        private static string SanitizeKey(string? fileKey)
        {
            if (string.IsNullOrWhiteSpace(fileKey))
            {
                throw Oops.Oh("文件键不能为空");
            }

            var key = fileKey.Replace('\\', '/').Trim();

            if (key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key) || key.Contains(':'))
            {
                throw Oops.Oh("非法的文件键");
            }

            return key.Trim('/');
        }
    }
}
