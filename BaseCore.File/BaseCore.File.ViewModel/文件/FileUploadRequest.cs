using BaseCore.Files.Model;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.ViewModel
{
    /// <summary>
    /// 文件上传的附加参数（multipart/form-data 里的普通字段，统一用类承载，不再走查询串）
    /// </summary>
    /// <remarks>
    /// 文件本体仍是 <c>IFormFile</c>（multipart 必须以文件部件传递），其余参数全部走这个类：
    /// 前端只要把字段塞进 form-data，不用再拼 <c>?bizType=xx&amp;isPublic=true</c> 这种查询串。
    /// </remarks>
    public class FileUploadRequest
    {
        /// <summary>
        /// 业务类型（如 avatar、contract），为空时归到 default 目录
        /// </summary>
        public string? BizType { get; set; }

        /// <summary>
        /// 业务主键（可选，用于反查业务单据）
        /// </summary>
        public string? BizId { get; set; }

        /// <summary>
        /// 是否公开（公开文件允许匿名通过 /api/file/stream 读取）
        /// </summary>
        public bool IsPublic { get; set; }

        /// <summary>
        /// 指定存储提供方（为空则用 FileStorage:Provider 的默认值）
        /// </summary>
        public FileStorageProviderEnum? Provider { get; set; }
    }
}
