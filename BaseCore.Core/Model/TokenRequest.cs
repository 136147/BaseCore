using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Core.Model
{
    /// <summary>
    /// OAuth 2.0 Token 请求参数
    /// </summary>
    public class TokenRequest
    {
        /// <summary>
        /// 授权类型（固定为 client_credentials）
        /// </summary>
        public string grant_type { get; set; } = "client_credentials";

        /// <summary>
        /// 客户端 ID
        /// </summary>
        public string client_id { get; set; } = string.Empty;

        /// <summary>
        /// 客户端密钥
        /// </summary>
        public string client_secret { get; set; } = string.Empty;

        /// <summary>
        /// 请求的权限范围（可选）
        /// </summary>
        public string scope { get; set; } = string.Empty;
    }
}
