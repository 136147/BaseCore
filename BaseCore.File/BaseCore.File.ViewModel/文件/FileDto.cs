using BaseCore.Files.Model;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.ViewModel
{
    /// <summary>
    /// 查询对外DTO类
    /// </summary>
    public class SysFileOutDto : SysFile
    {
    }

    /// <summary>
    /// 保存DTO类
    /// </summary>
    public class SysFileSaveDto : SysFile
    {
    }

    /// <summary>
    /// 文件查询条件
    /// </summary>
    public class SysFileSearchDto : BaseSearch
    {
        /// <summary>
        /// 原始文件名（模糊匹配）
        /// </summary>
        public string? OriginalName { get; set; }

        /// <summary>
        /// 业务类型
        /// </summary>
        public string? BizType { get; set; }

        /// <summary>
        /// 业务主键
        /// </summary>
        public string? BizId { get; set; }

        /// <summary>
        /// 存储提供方
        /// </summary>
        public FileStorageProviderEnum? StorageProvider { get; set; }

        /// <summary>
        /// 创建时间起
        /// </summary>
        public DateTime? StartTime { get; set; }

        /// <summary>
        /// 创建时间止
        /// </summary>
        public DateTime? EndTime { get; set; }
    }
}
