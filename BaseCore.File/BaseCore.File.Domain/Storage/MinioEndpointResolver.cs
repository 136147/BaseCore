using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using System;
using System.Linq;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// MinIO 服务地址解析：后台「应用配置」里 <c>code = minio</c> 的那一行优先，
    /// appsettings 的 <c>FileStorage:Minio:Endpoint</c> 兜底。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么放库里：换 MinIO 机器/端口时不用登服务器改 appsettings、也不用重启宿主，
    /// 在「应用配置」页面改那一格地址即可（缓存在 60 秒内自然过期）。
    /// </para>
    /// <para>
    /// 读库失败（启动早期库还没就绪、个别后台任务没有作用域）不能把文件上传打挂：
    /// 静默回落配置文件里的地址，并缓存这次结果一小段时间，避免每次都去撞一个不可用的库。
    /// </para>
    /// </remarks>
    internal static class MinioEndpointResolver
    {
        /// <summary>「应用配置」里表示对象存储的编码（写库时与 DBInit 的种子一致）</summary>
        public const string AppCode = DBSeedService.MinioAppCode;

        /// <summary>结果缓存时长：页面上改完地址，最多等这么久生效</summary>
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

        private static readonly object Sync = new();
        private static string? _cached;
        private static DateTime _expiresAtUtc = DateTime.MinValue;

        /// <summary>
        /// 取当前生效的 MinIO 地址（可以是 <c>http://host:port</c>，也可以是 <c>host:port</c>）。
        /// </summary>
        public static string Resolve()
        {
            lock (Sync)
            {
                if (!string.IsNullOrEmpty(_cached) && DateTime.UtcNow < _expiresAtUtc)
                {
                    return _cached!;
                }
            }

            var fallback = (FileStorageSetting.Current.Minio.Endpoint ?? string.Empty).Trim();

            string? fromAppConfig;
            try
            {
                fromAppConfig = ReadFromAppConfig();
            }
            catch
            {
                // 库不可用：退回配置文件，别让上传/下载因为查配置而失败
                fromAppConfig = null;
            }

            var resolved = string.IsNullOrWhiteSpace(fromAppConfig) ? fallback : fromAppConfig!.Trim();

            lock (Sync)
            {
                _cached = resolved;
                _expiresAtUtc = DateTime.UtcNow.Add(CacheFor);
            }

            return resolved;
        }

        /// <summary>丢掉缓存，下一次取地址立刻读库（改完配置需要即时生效时调用）</summary>
        public static void Invalidate()
        {
            lock (Sync)
            {
                _cached = null;
                _expiresAtUtc = DateTime.MinValue;
            }
        }

        /// <summary>
        /// 读「应用配置」里的 MinIO 地址；没有/停用/软删/地址为空都返回 null。
        /// </summary>
        private static string? ReadFromAppConfig()
        {
            using var db = ConnInit.GetDbNew();

            var row = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.IsEnabled && x.Code == AppCode)
                .OrderBy(x => x.CreatedTime)
                .First();

            var url = row?.Url?.Trim();
            return string.IsNullOrWhiteSpace(url) ? null : url;
        }
    }
}
