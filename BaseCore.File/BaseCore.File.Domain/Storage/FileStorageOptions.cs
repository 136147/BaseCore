using BaseCore.Files.Model;
using Furion;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 文件存储配置（appsettings 的 FileStorage 段）
    /// </summary>
    public class FileStorageOptions
    {
        /// <summary>
        /// 默认存储提供方。
        /// 默认 Minio（需求：文件管理默认走对象存储）；本机没有 Minio 时把 appsettings 的
        /// FileStorage:Provider 改回 Local 即可，配置优先于这里的默认值。
        /// </summary>
        public FileStorageProviderEnum Provider { get; set; } = FileStorageProviderEnum.Minio;

        /// <summary>
        /// 单文件大小上限（MB）
        /// </summary>
        public int MaxSizeMB { get; set; } = 50;

        /// <summary>
        /// 允许的扩展名（小写含点）；为空表示不限制
        /// </summary>
        public string[] AllowedExtensions { get; set; } = [];

        /// <summary>
        /// 临时下载地址有效期（秒）
        /// </summary>
        public int UrlExpireSeconds { get; set; } = 3600;

        /// <summary>
        /// 本地磁盘
        /// </summary>
        public LocalStorageOptions Local { get; set; } = new();

        /// <summary>
        /// MinIO
        /// </summary>
        public MinioStorageOptions Minio { get; set; } = new();

        /// <summary>
        /// 本地磁盘配置
        /// </summary>
        public class LocalStorageOptions
        {
            /// <summary>
            /// 根目录；相对路径以程序目录为基准
            /// </summary>
            public string RootPath { get; set; } = "Data/Files";

            /// <summary>
            /// 对外访问前缀（拼在 fileKey 前面），默认走本服务的下载接口
            /// </summary>
            public string? PublicBaseUrl { get; set; } = "/api/file/stream";
        }

        /// <summary>
        /// MinIO 配置
        /// </summary>
        public class MinioStorageOptions
        {
            /// <summary>
            /// 服务地址，可带 http/https 前缀（如 http://localhost:9000）
            /// </summary>
            public string Endpoint { get; set; } = "http://localhost:9000";

            /// <summary>
            /// 访问密钥
            /// </summary>
            public string AccessKey { get; set; } = string.Empty;

            /// <summary>
            /// 密钥
            /// </summary>
            public string SecretKey { get; set; } = string.Empty;

            /// <summary>
            /// 桶名；不存在时首次上传自动创建
            /// </summary>
            public string Bucket { get; set; } = "basecore";

            /// <summary>
            /// 是否使用 https（Endpoint 已带 scheme 时以 Endpoint 为准）
            /// </summary>
            public bool UseSSL { get; set; }

            /// <summary>
            /// 区域（可空）
            /// </summary>
            public string? Region { get; set; }

            /// <summary>
            /// 对外访问前缀（拼在 fileKey 前面），默认空 = 返回 MinIO 预签名地址
            /// <para>
            /// 填 <c>/api/file/stream</c> 时改成「由本站点流式输出」：浏览器只访问站点自己的地址，
            /// 完全不需要能直连 MinIO。适合「MinIO 只监听 127.0.0.1 / 站点只有一个公网入口
            /// （IIS 反向代理、单端口隧道）」的部署形态——那种形态下无法把 MinIO 挂在站点的子路径上，
            /// 因为 MinIO 不支持子路径部署，S3 SigV4 的规范请求路径里带着桶名，代理剥掉前缀后签名必错。
            /// 代价是文件字节要经过应用进程转发（受 MaxSizeMB 约束），换来的是桶可以保持私有、MinIO 不出网。
            /// </para>
            /// </summary>
            public string? PublicBaseUrl { get; set; }
        }
    }

    /// <summary>
    /// 文件存储配置的只读入口（首次访问时从配置读取并缓存）
    /// </summary>
    public static class FileStorageSetting
    {
        private static readonly Lazy<FileStorageOptions> _options =
            new(() => ConfigAccessor.Get<FileStorageOptions>("FileStorage") ?? new FileStorageOptions());

        /// <summary>
        /// 当前生效的配置
        /// </summary>
        public static FileStorageOptions Current => _options.Value;
    }
}
