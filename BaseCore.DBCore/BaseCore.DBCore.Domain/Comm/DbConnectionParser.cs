using System;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 连接字符串解析助手：从明文连接串里取出服务器与库名，供界面展示（服务器 / 数据库两列）。
    /// </summary>
    /// <remarks>
    /// 只做「展示用」的轻量解析，不校验连接串本身是否合法——真正的合法性由用户点保存时的数据库客户端决定。
    /// 键名大小写不敏感，并兼容 PostgreSQL（Host/Database）、MySQL（Server/Database）、
    /// SQL Server（Data Source/Initial Catalog）、Oracle（Data Source）几种常见写法。
    /// </remarks>
    public static class DbConnectionParser
    {
        /// <summary>服务器键名候选</summary>
        private static readonly string[] HostKeys = ["Server", "Host", "Data Source", "DataSource", "Address", "Addr"];

        /// <summary>数据库键名候选</summary>
        private static readonly string[] DatabaseKeys = ["Database", "Initial Catalog", "DB", "DbName"];

        /// <summary>
        /// 解析出服务器与数据库名（取不到返回空串）
        /// </summary>
        public static (string Host, string Database) Describe(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return (string.Empty, string.Empty);
            }

            return (Segment(connectionString, HostKeys), Segment(connectionString, DatabaseKeys));
        }

        /// <summary>
        /// 从连接字符串里取某个键的值（键名大小写不敏感、支持别名）
        /// </summary>
        public static string Segment(string connectionString, params string[] keys)
        {
            foreach (var segment in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = segment.IndexOf('=');
                if (index <= 0)
                {
                    continue;
                }

                var key = segment[..index].Trim();
                if (Array.Exists(keys, x => string.Equals(x, key, StringComparison.OrdinalIgnoreCase)))
                {
                    return segment[(index + 1)..].Trim();
                }
            }

            return string.Empty;
        }
    }
}
