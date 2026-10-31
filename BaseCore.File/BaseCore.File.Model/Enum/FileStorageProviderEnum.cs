using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Model
{
    /// <summary>
    /// 文件存储提供方（配置里写枚举名，如 "Local"、"Minio"）
    /// 新增厂商：①加枚举值 ②实现 IFileStorageProvider ③在 FileStorageProviderResolver 的类型表里登记
    /// </summary>
    public enum FileStorageProviderEnum
    {
        /// <summary>
        /// 未指定（使用配置文件里的默认提供方）
        /// </summary>
        Unspecified = 0,

        /// <summary>
        /// 本地磁盘（开发、单机部署；零外部依赖）
        /// </summary>
        Local = 1,

        /// <summary>
        /// MinIO（自建对象存储，S3 兼容）
        /// </summary>
        Minio = 2,

        /// <summary>
        /// 阿里云 OSS
        /// </summary>
        AliyunOss = 3,

        /// <summary>
        /// 华为云 OBS
        /// </summary>
        HuaweiObs = 4,
    }
}
