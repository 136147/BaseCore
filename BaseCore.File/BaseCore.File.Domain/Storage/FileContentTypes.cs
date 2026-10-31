using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 扩展名 → Content-Type 的轻量映射（不引入 Microsoft.AspNetCore.StaticFiles，便于在纯类库中使用）
    /// </summary>
    public static class FileContentTypes
    {
        /// <summary>
        /// 默认类型
        /// </summary>
        public const string Default = "application/octet-stream";

        private static readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase)
        {
            [".txt"] = "text/plain",
            [".log"] = "text/plain",
            [".csv"] = "text/csv",
            [".json"] = "application/json",
            [".xml"] = "application/xml",
            [".html"] = "text/html",
            [".htm"] = "text/html",
            [".css"] = "text/css",
            [".js"] = "application/javascript",
            [".pdf"] = "application/pdf",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".ppt"] = "application/vnd.ms-powerpoint",
            [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".bmp"] = "image/bmp",
            [".webp"] = "image/webp",
            [".svg"] = "image/svg+xml",
            [".ico"] = "image/x-icon",
            [".mp3"] = "audio/mpeg",
            [".wav"] = "audio/wav",
            [".mp4"] = "video/mp4",
            [".webm"] = "video/webm",
            [".zip"] = "application/zip",
            [".rar"] = "application/vnd.rar",
            [".7z"] = "application/x-7z-compressed",
            [".gz"] = "application/gzip",
            [".tar"] = "application/x-tar",
        };

        /// <summary>
        /// 根据扩展名取 Content-Type
        /// </summary>
        public static string Get(string? extension)
        {
            if (string.IsNullOrWhiteSpace(extension))
            {
                return Default;
            }

            var ext = extension.StartsWith('.') ? extension : "." + extension;
            return _map.TryGetValue(ext, out var type) ? type : Default;
        }

        /// <summary>
        /// 根据文件名取扩展名（小写，含点；无扩展名返回空串）
        /// </summary>
        public static string GetExtension(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return string.Empty;
            }

            var ext = Path.GetExtension(fileName);
            return string.IsNullOrEmpty(ext) ? string.Empty : ext.ToLowerInvariant();
        }
    }
}
