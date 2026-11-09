using BaseCore.Admin.Infrastructure;
using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace BaseCore.Admin.Extensions
{
    /// <summary>
    /// 后台界面宿主接线（partial）—— 端点辅助方法。
    /// </summary>
    /// <remarks>从 <c>BaseCoreAdminExtensions.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class BaseCoreAdminExtensions
    {
        #region 端点辅助方法

        /// <summary>Excel 的媒体类型（导入模板/导出文件都用它）</summary>
        public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>
        /// 解析导出代理带过来的筛选串（<c>key=value;key2=value2</c>），转成后端要的「列名 → 值」字典。
        /// </summary>
        /// <remarks>
        /// 值本身允许带模式前缀（<c>eq:</c> / <c>like:</c> / <c>in:</c>），这里不解释模式，
        /// 原样交给后端；值里的特殊字符由前端做过 <c>Uri.EscapeDataString</c>，
        /// 所以这里要还原，否则关键字里带 <c>;</c>/<c>=</c> 时会被拆坏。
        /// </remarks>
        private static Dictionary<string, string?> ParseTransferFilters(string? filters)
        {
            var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(filters))
            {
                return result;
            }

            foreach (var pair in filters.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = pair.IndexOf('=');
                if (index <= 0)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(pair[..index].Trim());
                var value = Uri.UnescapeDataString(pair[(index + 1)..].Trim());
                if (key.Length == 0 || value.Length == 0)
                {
                    continue;
                }

                result[key] = value;
            }

            return result;
        }

        /// <summary>
        /// 设备键归一化：只接受 8~128 位字母、数字、下划线、中划线（与框架侧 <c>LoginSessionHelper.NormalizeDeviceId</c>
        /// 的规则一致）。登录页的机器指纹形如 <c>mf_1a2b3c4d5e6f7a8b</c>，不合规的一律当没传。
        /// </summary>
        private static string? NormalizeDeviceKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();
            if (trimmed.Length is < 8 or > 128)
            {
                return null;
            }

            foreach (var ch in trimmed)
            {
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '-')
                {
                    return null;
                }
            }

            return trimmed;
        }

        #endregion
    }
}
