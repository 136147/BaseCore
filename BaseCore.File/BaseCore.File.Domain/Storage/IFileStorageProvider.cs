using BaseCore.Files.Model;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 存储提供方抽象：新增华为云 OBS、阿里云 OSS 等只需实现本接口
    /// 约定：fileKey 是相对键（如 "avatar/2026/02/14/123.png"），不含桶名、不含前导斜杠
    /// </summary>
    public interface IFileStorageProvider
    {
        /// <summary>
        /// 提供方类型
        /// </summary>
        FileStorageProviderEnum ProviderType { get; }

        /// <summary>
        /// 写入对象
        /// </summary>
        /// <param name="stream">数据流（从 0 位置开始读）</param>
        /// <param name="length">字节长度</param>
        /// <param name="fileKey">相对键</param>
        /// <param name="contentType">内容类型</param>
        /// <param name="cancellationToken">取消令牌</param>
        Task<FileStorageObject> PutAsync(Stream stream, long length, string fileKey, string? contentType, CancellationToken cancellationToken = default);

        /// <summary>
        /// 读取对象；不存在返回 null
        /// </summary>
        Task<FileStorageContent?> GetAsync(string fileKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// 删除对象（不存在也视为成功）
        /// </summary>
        Task<bool> RemoveAsync(string fileKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// 对象是否存在
        /// </summary>
        Task<bool> ExistsAsync(string fileKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// 获取访问地址（对象存储返回临时签名地址，本地磁盘返回本服务下载地址）
        /// </summary>
        Task<string> GetUrlAsync(string fileKey, int? expireSeconds = null);
    }

    /// <summary>
    /// 写入结果
    /// </summary>
    /// <param name="FileKey">相对键</param>
    /// <param name="Bucket">桶名（本地磁盘为空）</param>
    /// <param name="Url">访问地址</param>
    /// <param name="Size">字节长度</param>
    public sealed record FileStorageObject(string FileKey, string? Bucket, string? Url, long Size);

    /// <summary>
    /// 读取结果
    /// </summary>
    /// <param name="Stream">数据流</param>
    /// <param name="ContentType">内容类型</param>
    /// <param name="Length">字节长度</param>
    public sealed record FileStorageContent(Stream Stream, string? ContentType, long Length);
}
