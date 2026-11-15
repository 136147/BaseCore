using BaseCore.DBCore.Model;
using SqlSugar;
using System.Collections.Concurrent;

namespace BaseCore
{
    /// <summary>
    /// 运行期安全配置（默认密码 / JWT 超时）的读取入口。
    /// </summary>
    /// <remarks>
    /// 为什么放在 SYS_CONFIG：
    /// ①用户要能在「系统配置」「平台配置」「平台基础数据」三处直接改，改配置文件必须重启；
    /// ②平台行（TenantId=PLATFORM）是全局默认，各租户可以有自己的行覆盖；
    /// ③登录签发令牌与新增用户都发生在请求里，读一次数据库即可，配合 30 秒缓存避免每次请求都查。
    ///
    /// 取值优先级：本租户行 → 平台行（PLATFORM）→ 代码兜底默认值（默认密码 123456 / JWT 取 jwt.json）。
    /// 非法值（空、非数字、≤0）一律当作“没配置”，回落到下一级。
    /// </remarks>
    public static class RuntimeSettingHelper
    {
        /// <summary>默认密码在 SYS_CONFIG 里的编码</summary>
        public const string DefaultPasswordCode = "sys.defaultPassword";

        /// <summary>默认密码在 SYS_CONFIG 里的名称</summary>
        public const string DefaultPasswordName = "默认密码";

        /// <summary>
        /// JWT 超时（分钟）在 SYS_CONFIG 里的编码。
        /// 注意 SYS_CONFIG.CODE 是 varchar(20)：原来的 sys.jwtExpiredMinutes 有 21 个字符，
        /// 保存时会报 22001 value too long，所以缩短成 sys.jwtTimeout。
        /// </summary>
        public const string JwtExpiredCode = "sys.jwtTimeout";

        /// <summary>JWT 超时在 SYS_CONFIG 里的名称</summary>
        public const string JwtExpiredName = "JWT 超时时间(分钟)";

        /// <summary>网格「垃圾站」（软删除数据恢复）开关在 SYS_CONFIG 里的编码（CODE 是 varchar(20)，必须短）</summary>
        public const string RecycleBinCode = "sys.recycle";

        /// <summary>网格「垃圾站」开关在 SYS_CONFIG 里的名称</summary>
        public const string RecycleBinName = "垃圾站（软删除恢复）";

        /// <summary>
        /// 打印预览开关在 SYS_CONFIG 里的编码（CODE 是 varchar(20)，本编码 16 个字符）。
        /// 关闭后打印服务不再弹预览界面，取了模板正文就直接调浏览器打印。
        /// </summary>
        public const string PrintPreviewCode = "sys.printPreview";

        /// <summary>打印预览开关在 SYS_CONFIG 里的名称</summary>
        public const string PrintPreviewName = "打印预览";

        /// <summary>
        /// 日志保留期（天）在 SYS_CONFIG 里的编码（CODE 是 varchar(20)，本编码 16 个字符）。
        /// 作用对象：SYS_OPERATION_LOG 与 API_ACCESS_LOG 两张表。
        /// </summary>
        public const string LogRetentionCode = "sys.logRetention";

        /// <summary>日志保留期在 SYS_CONFIG 里的名称</summary>
        public const string LogRetentionName = "日志保留（天）";

        /// <summary>日志保留期的默认值（天）：需求约定的出厂值</summary>
        public const int DefaultLogRetentionDays = 180;

        /// <summary>日志保留期的下限/上限（天）：1 天 ~ 10 年，超出视为配置错误</summary>
        private const int LogRetentionMinDays = 1;
        private const int LogRetentionMaxDays = 3650;

        /// <summary>平台行的租户编码占位值（与登录验证码开关共用同一个约定）</summary>
        public const string PlatformScope = "PLATFORM";

        /// <summary>默认密码的兜底值</summary>
        public const string FallbackPassword = "123456";

        /// <summary>JWT 超时的下限/上限（分钟）：1 分钟 ~ 7 天，超出视为配置错误</summary>
        private const int JwtMinMinutes = 1;
        private const int JwtMaxMinutes = 7 * 24 * 60;

        /// <summary>缓存有效期：够短，改完配置不用重启也不用等太久</summary>
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

        private static readonly ConcurrentDictionary<string, (DateTime ExpireAt, string? Value)> Cache = new();

        /// <summary>清空缓存（保存配置后调用，立即生效）</summary>
        public static void Invalidate() => Cache.Clear();

        /// <summary>
        /// 解析默认密码：本租户行 → 平台行 → 123456。空值/空白一律视为没配置。
        /// </summary>
        public static string ResolveDefaultPassword(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, DefaultPasswordCode, tenantCode);
            return string.IsNullOrWhiteSpace(value) ? FallbackPassword : value!.Trim();
        }

        /// <summary>
        /// 解析 JWT 超时（分钟）：本租户行 → 平台行 → 服务配置文件（JWTSettings:ExpiredTime）。
        /// 配置成 0、负数、非数字、超出范围时都按“没配置”处理。
        /// </summary>
        public static int ResolveJwtExpiredMinutes(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, JwtExpiredCode, tenantCode);
            if (int.TryParse(value, out var minutes) && minutes >= JwtMinMinutes && minutes <= JwtMaxMinutes)
            {
                return minutes;
            }

            // 没配置 / 配置错误 → 取服务配置文件
            return JWTConfigHelper.ExpiredTime;
        }

        /// <summary>
        /// 判断某个配置是否正确配置（界面用来显示“跟随上级/跟随配置文件”）
        /// </summary>
        public static bool HasValidJwtExpired(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, JwtExpiredCode, tenantCode);
            return int.TryParse(value, out var minutes) && minutes >= JwtMinMinutes && minutes <= JwtMaxMinutes;
        }

        /// <summary>
        /// 是否开启网格「垃圾站」：本租户行 → 平台行 → 默认关闭。
        /// 认 1/true/yes/on/是/开（大小写不敏感），其它值一律当没开——恢复软删除数据是危险动作，宁可关着。
        /// </summary>
        public static bool ResolveRecycleBinEnabled(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, RecycleBinCode, tenantCode);
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            return value.Trim().ToLowerInvariant() switch
            {
                "1" or "true" or "yes" or "on" or "是" or "开" => true,
                _ => false
            };
        }

        /// <summary>
        /// 是否开启「打印预览」：本租户行 → 平台行 → <b>默认开启</b>。
        /// 认 0/false/no/off/否/关（大小写不敏感）为关闭，其它值（含没配置）都当开启——
        /// 打印是生产动作，用户没配过时应该保留「先看清楚再打」的预览步骤。
        /// </summary>
        public static bool ResolvePrintPreviewEnabled(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, PrintPreviewCode, tenantCode);
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            return value.Trim().ToLowerInvariant() switch
            {
                "0" or "false" or "no" or "off" or "否" or "关" => false,
                _ => true
            };
        }

        /// <summary>
        /// 解析日志保留期（天）：本租户行 → 平台行 → 默认 180 天。
        /// 配置成 0、负数、非数字、超出范围时都按「没配置」处理，回落到下一级，
        /// 避免一个手滑的 0 变成「下次清理把日志全删了」。
        /// </summary>
        public static int ResolveLogRetentionDays(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, LogRetentionCode, tenantCode);
            if (int.TryParse(value, out var days) && days >= LogRetentionMinDays && days <= LogRetentionMaxDays)
            {
                return days;
            }

            return DefaultLogRetentionDays;
        }

        /// <summary>
        /// 判断日志保留期是否被正确配置（界面用来显示「跟随平台 / 默认 180 天」）。
        /// </summary>
        public static bool HasValidLogRetention(ISqlSugarClient db, string? tenantCode)
        {
            var value = ReadCached(db, LogRetentionCode, tenantCode);
            return int.TryParse(value, out var days) && days >= LogRetentionMinDays && days <= LogRetentionMaxDays;
        }

        private static string? ReadCached(ISqlSugarClient db, string code, string? tenantCode)
        {
            var scope = string.IsNullOrWhiteSpace(tenantCode) ? PlatformScope : tenantCode!.Trim();
            var key = code + "|" + scope;
            if (Cache.TryGetValue(key, out var hit) && hit.ExpireAt > DateTime.UtcNow)
            {
                return hit.Value;
            }

            var value = Read(db, code, scope);
            Cache[key] = (DateTime.UtcNow.Add(CacheTtl), value);
            return value;
        }

        /// <summary>本作用域行 → 平台行（作用域本身就是平台时不重复查）</summary>
        private static string? Read(ISqlSugarClient db, string code, string scope)
        {
            var own = ReadRow(db, code, scope);
            if (!string.IsNullOrWhiteSpace(own))
            {
                return own;
            }

            return string.Equals(scope, PlatformScope, StringComparison.OrdinalIgnoreCase)
                ? null
                : ReadRow(db, code, PlatformScope);
        }

        private static string? ReadRow(ISqlSugarClient db, string code, string scope)
        {
            return db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted)
                .Where(x => x.TenantId == scope)
                .Where(x => x.Code == code)
                .Select(x => x.Value)
                .First();
        }
    }
}
