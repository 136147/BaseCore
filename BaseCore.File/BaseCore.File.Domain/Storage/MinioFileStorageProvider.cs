using BaseCore.Files.Model;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// MinIO 存储提供方（S3 兼容）
    /// 桶不存在时首次写入自动创建；访问地址走预签名 URL，因此桶可以保持私有
    /// </summary>
    public class MinioFileStorageProvider : IFileStorageProvider, ISingleton
    {
        /// <inheritdoc />
        public FileStorageProviderEnum ProviderType => FileStorageProviderEnum.Minio;

        private static readonly SemaphoreSlim _bucketLock = new(1, 1);
        private static IMinioClient? _client;
        private static bool _bucketReady;

        /// <summary>
        /// 配置
        /// </summary>
        private static FileStorageOptions.MinioStorageOptions Options => FileStorageSetting.Current.Minio;

        /// <summary>
        /// 客户端（进程内单例）
        /// </summary>
        private static IMinioClient Client
        {
            get
            {
                if (_client is not null)
                {
                    return _client;
                }

                var endpoint = Options.Endpoint?.Trim() ?? string.Empty;
                var useSsl = Options.UseSSL;

                // Endpoint 允许带 http(s)://，此时以 scheme 决定是否 SSL
                if (endpoint.Contains("://", StringComparison.Ordinal))
                {
                    var uri = new Uri(endpoint);
                    useSsl = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
                    endpoint = uri.Authority;
                }

                if (string.IsNullOrWhiteSpace(endpoint))
                {
                    throw Oops.Oh("未配置 FileStorage:Minio:Endpoint");
                }

                var builder = new MinioClient()
                    .WithEndpoint(endpoint)
                    .WithCredentials(Options.AccessKey, Options.SecretKey);

                if (useSsl)
                {
                    builder = builder.WithSSL();
                }

                _client = builder.Build();
                return _client;
            }
        }

        /// <summary>
        /// 桶名
        /// </summary>
        private static string Bucket => string.IsNullOrWhiteSpace(Options.Bucket) ? "basecore" : Options.Bucket;

        /// <inheritdoc />
        public async Task<FileStorageObject> PutAsync(Stream stream, long length, string fileKey, string? contentType, CancellationToken cancellationToken = default)
        {
            await EnsureBucketAsync(cancellationToken);

            try
            {
                var args = new PutObjectArgs()
                    .WithBucket(Bucket)
                    .WithObject(fileKey)
                    .WithStreamData(stream)
                    .WithObjectSize(length)
                    .WithContentType(string.IsNullOrWhiteSpace(contentType) ? FileContentTypes.Default : contentType);

                await Client.PutObjectAsync(args, cancellationToken);
            }
            catch (MinioException ex)
            {
                throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
            }

            var url = await GetUrlAsync(fileKey);
            return new FileStorageObject(fileKey, Bucket, url, length);
        }

        /// <inheritdoc />
        public async Task<FileStorageContent?> GetAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            try
            {
                // 读入内存：单文件上限由 MaxSizeMB 控制（默认 50MB），避免调用方忘记释放临时流
                var buffer = new MemoryStream();
                var args = new GetObjectArgs()
                    .WithBucket(Bucket)
                    .WithObject(fileKey)
                    .WithCallbackStream(source => source.CopyTo(buffer));

                await Client.GetObjectAsync(args, cancellationToken);

                if (buffer.Length == 0)
                {
                    buffer.Dispose();
                    return null;
                }

                buffer.Position = 0;
                return new FileStorageContent(buffer, FileContentTypes.Get(System.IO.Path.GetExtension(fileKey)), buffer.Length);
            }
            catch (ObjectNotFoundException)
            {
                return null;
            }
            catch (MinioException ex)
            {
                throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
            }
        }

        /// <inheritdoc />
        public async Task<bool> RemoveAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            try
            {
                await Client.RemoveObjectAsync(new RemoveObjectArgs().WithBucket(Bucket).WithObject(fileKey), cancellationToken);
                return true;
            }
            catch (ObjectNotFoundException)
            {
                return true;
            }
            catch (MinioException ex)
            {
                throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
            }
        }

        /// <inheritdoc />
        public async Task<bool> ExistsAsync(string fileKey, CancellationToken cancellationToken = default)
        {
            try
            {
                await Client.StatObjectAsync(new StatObjectArgs().WithBucket(Bucket).WithObject(fileKey), cancellationToken);
                return true;
            }
            catch (ObjectNotFoundException)
            {
                return false;
            }
            catch (MinioException ex)
            {
                throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
            }
        }

        /// <inheritdoc />
        public async Task<string> GetUrlAsync(string fileKey, int? expireSeconds = null)
        {
            var seconds = expireSeconds.GetValueOrDefault();
            if (seconds <= 0)
            {
                seconds = FileStorageSetting.Current.UrlExpireSeconds;
            }

            // MinIO 预签名有效期上限 7 天
            seconds = Math.Clamp(seconds, 1, 7 * 24 * 3600);

            try
            {
                var args = new PresignedGetObjectArgs()
                    .WithBucket(Bucket)
                    .WithObject(fileKey)
                    .WithExpiry(seconds);

                return await Client.PresignedGetObjectAsync(args);
            }
            catch (MinioException ex)
            {
                throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
            }
        }

        /// <summary>
        /// 确保桶存在（首次写入时创建一次）
        /// </summary>
        private static async Task EnsureBucketAsync(CancellationToken cancellationToken)
        {
            if (_bucketReady)
            {
                return;
            }

            await _bucketLock.WaitAsync(cancellationToken);
            try
            {
                if (_bucketReady)
                {
                    return;
                }

                try
                {
                    var exists = await Client.BucketExistsAsync(new BucketExistsArgs().WithBucket(Bucket), cancellationToken);
                    if (!exists)
                    {
                        await Client.MakeBucketAsync(new MakeBucketArgs().WithBucket(Bucket), cancellationToken);
                    }
                }
                catch (MinioException ex)
                {
                    throw Oops.Oh($"MinIO 存储操作失败（{Options.Endpoint}）：{ex.Message}");
                }

                _bucketReady = true;
            }
            finally
            {
                _bucketLock.Release();
            }
        }
    }
}
