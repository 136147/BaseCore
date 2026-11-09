using BaseCore.DBCore.Model.Base;
using LogHelper;
using System;
using System.Linq;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 连接解析器：给定「连接别名 / 租户编码」，返回 <c>DBConfig</c> 里实际存在的 <c>ConfigId</c>
    /// </summary>
    /// <remarks>
    /// 之所以要单独一层：之前 <c>BaseServiceT</c> 直接用 <c>Tenant.GetCurrentConfigIds().FirstOrDefault()</c>，
    /// 表现是「配了多个连接，永远只认第一个」，且配错的别名会被 SqlSugar 解析成 null 连接（500），
    /// 排查时看到的是空引用而不是「你要的连接不存在」。
    /// 现在的规则：精确匹配别名/租户 → 匹配 <c>DefaultCode</c> → 退化到第一个（并写日志），永远返回一个可用连接。
    /// </remarks>
    public interface ITenantConnectionResolver
    {
        /// <summary>
        /// 解析连接别名
        /// </summary>
        /// <param name="configIdOrTenant">连接别名（<c>DBConfig[].Code</c>）或租户编码（<c>DBConfig[].Tenant</c>）</param>
        string Resolve(string? configIdOrTenant = null);
    }

    /// <summary>
    /// 默认实现：基于 <c>appsettings:DBConfig</c>
    /// </summary>
    public sealed class TenantConnectionResolver : ITenantConnectionResolver
    {
        /// <inheritdoc />
        public string Resolve(string? configIdOrTenant = null)
        {
            var configs = DBConfigHelper.RequireDBConfig();

            if (!string.IsNullOrWhiteSpace(configIdOrTenant))
            {
                var matched = configs.FirstOrDefault(x =>
                    string.Equals(x.ConfigId, configIdOrTenant, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.Tenant, configIdOrTenant, StringComparison.OrdinalIgnoreCase));

                if (matched is not null)
                {
                    return matched.ConfigId;
                }

                LogSaveHelper.LogSaveError(
                    $"未找到数据库连接 {configIdOrTenant}",
                    $"DBConfig 现有连接：{string.Join(", ", configs.Select(x => x.ConfigId))}");
            }

            var defaultCode = DBConfigHelper.DefaultCode;
            var fallback = configs.FirstOrDefault(x =>
                string.Equals(x.ConfigId, defaultCode, StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.Tenant, defaultCode, StringComparison.OrdinalIgnoreCase));

            if (fallback is not null)
            {
                return fallback.ConfigId;
            }

            // 只有一个连接时这是正常路径；多个连接时说明 DefaultCode 没对上任何一个，退到第一个并留痕
            if (configs.Count > 1)
            {
                LogSaveHelper.LogSaveError(
                    $"DefaultCode={defaultCode} 未匹配任何数据库连接，已回退到第一个连接 {configs[0].ConfigId}",
                    $"DBConfig 现有连接：{string.Join(", ", configs.Select(x => x.ConfigId))}");
            }

            return configs[0].ConfigId;
        }
    }
}
