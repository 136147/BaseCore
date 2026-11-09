using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.Files.Model
{
    /// <summary>
    /// 文件存储提供方（配置里写枚举名，如 "Local"、"Minio"）
    /// 新增厂商：①加枚举值 ②实现 IFileStorageProvider ③在 FileStorageProviderResolver 的类型表里登记
    /// </summary>
    /// <remarks>
    /// 每个值都带 <see cref="DescriptionAttribute"/>：界面下拉与表格直接用 Description 当显示文本
    /// （`UiController.BuildFieldMetas` 读它），所以不要再在页面里手写"0=Local,1=Minio"这种
    /// 与枚举序号对不上的候选值（早期版本就是这样，导致库里存 2 时界面显示"2"）。
    /// </remarks>
    public enum FileStorageProviderEnum
    {
        /// <summary>
        /// 未指定（使用配置文件里的默认提供方）
        /// </summary>
        [Description("跟随服务端配置")]
        Unspecified = 0,

        /// <summary>
        /// 本地磁盘（开发、单机部署；零外部依赖）
        /// </summary>
        [Description("本地磁盘")]
        Local = 1,

        /// <summary>
        /// MinIO（自建对象存储，S3 兼容）
        /// </summary>
        [Description("MinIO 对象存储")]
        Minio = 2,

        /// <summary>
        /// 阿里云 OSS
        /// </summary>
        [Description("阿里云 OSS")]
        AliyunOss = 3,

        /// <summary>
        /// 华为云 OBS
        /// </summary>
        [Description("华为云 OBS")]
        HuaweiObs = 4,
    }
}
