using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Model
{
    /// <summary>
    /// 文件元数据
    /// 二进制内容存到存储提供方（本地磁盘 / MinIO / OSS …），本表只记录位置与业务归属
    /// </summary>
    [SugarTable("SYS_FILE", IsCreateTableFiledSort = true, TableDescription = "文件元数据")]
    public class SysFile : BaseModel
    {
        /// <summary>
        /// 存储提供方
        /// </summary>
        [SugarColumn(ColumnDescription = "存储提供方")]
        public FileStorageProviderEnum StorageProvider { get; set; }

        /// <summary>
        /// 存储桶（对象存储用；本地磁盘为空）
        /// </summary>
        [SugarColumn(ColumnDescription = "存储桶", IsNullable = true, Length = 64)]
        public string? Bucket { get; set; }

        /// <summary>
        /// 对象键 / 存储相对路径（不含桶名与前缀）
        /// </summary>
        [SugarColumn(ColumnDescription = "对象键", IsNullable = false, Length = 512)]
        public string FileKey { get; set; } = string.Empty;

        /// <summary>
        /// 上传时的原始文件名
        /// </summary>
        [SugarColumn(ColumnDescription = "原始文件名", IsNullable = false, Length = 256)]
        public string OriginalName { get; set; } = string.Empty;

        /// <summary>
        /// 扩展名（小写，含点）
        /// </summary>
        [SugarColumn(ColumnDescription = "扩展名", IsNullable = true, Length = 32)]
        public string? Ext { get; set; }

        /// <summary>
        /// 内容类型
        /// </summary>
        [SugarColumn(ColumnDescription = "内容类型", IsNullable = true, Length = 128)]
        public string? ContentType { get; set; }

        /// <summary>
        /// 字节大小
        /// </summary>
        [SugarColumn(ColumnDescription = "字节大小")]
        public long Size { get; set; }

        /// <summary>
        /// SHA256（用于秒传 / 去重）
        /// </summary>
        [SugarColumn(ColumnDescription = "SHA256", IsNullable = true, Length = 64)]
        public string? Sha256 { get; set; }

        /// <summary>
        /// 访问地址；临时地址会失效，长期访问请调用 GetUrl 接口
        /// </summary>
        [SugarColumn(ColumnDescription = "访问地址", IsNullable = true, Length = 512)]
        public string? Url { get; set; }

        /// <summary>
        /// 业务类型（如 avatar、contract；为空表示未归类）
        /// </summary>
        [SugarColumn(ColumnDescription = "业务类型", IsNullable = true, Length = 64)]
        public string? BizType { get; set; }

        /// <summary>
        /// 业务主键（与 BizType 一起定位归属的业务数据）
        /// </summary>
        [SugarColumn(ColumnDescription = "业务主键", IsNullable = true, Length = 64)]
        public string? BizId { get; set; }

        /// <summary>
        /// 是否公开访问（公开文件可匿名下载）
        /// </summary>
        [SugarColumn(ColumnDescription = "是否公开")]
        public bool IsPublic { get; set; }
    }
}
