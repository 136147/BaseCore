using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 应用级 Redis 键作用域：把配置 <c>AppCode</c> 作为前缀加在 BaseCore 写出的每个 Redis 键/频道上。
    /// <para>
    /// <b>要解决的问题</b>：同一台服务器上常常同时跑多个引用 BaseCore 包的服务（各自的宿主、各自的数据库），
    /// 却共用同一套 Redis。BaseCore 的键里只带租户编码和用户 Id，没有"哪个应用"这一维；
    /// 两个应用都存在 <c>DEFAULT</c> 租户、且种子账号的雪花 Id 相同时，
    /// 登录会话（<c>LoginCache:{租户}:{用户}:{设备}</c>）、用户菜单/权限缓存（<c>Menu:*</c> / <c>Permission:*</c>）、
    /// 流水号序列（<c>number:seq:*</c>）、后台界面会话（<c>UiSession:*</c>）、分布式锁与内部 Socket 频道就会互相覆盖，
    /// 表现出来就是"A 应用的登录把 B 应用踢下线"或"两个应用抢同一个流水号"。
    /// </para>
    /// <para>
    /// <b>怎么解决</b>：配置 <c>AppCode</c> 后，BaseCore 写 Redis 的键与频道统一加 <c>{AppCode}:</c> 前缀
    /// （<see cref="Scope"/>）。<c>AppCode</c> 留空时不加前缀，行为与旧版完全一致——单应用部署不需要改任何配置。
    /// 前缀只改键名，不换库：<c>Redis:LoginDb</c> / <c>CaptchaDb</c> / <c>DlsDb</c> / <c>SequenceDb</c> / <c>UserDb</c>
    /// 的库号分配照旧。
    /// </para>
    /// <para>
    /// 配置示例（appsettings.json）：
    /// <code>
    /// "AppCode": "PMCase"
    /// </code>
    /// 注意：<b>一旦改了 AppCode，旧键全部"看不见"</b>（等价于换了一套缓存），在线用户需要重新登录，
    /// 流水号会按数据库里已知的最大序号重新垫底（见 <c>SequenceService.IncrWithSeedAndExpireAsync</c>）。
    /// 所以 AppCode 应该在首次部署时就定下来，不要反复改。
    /// </para>
    /// </summary>
    public static class AppKeyScope
    {
        /// <summary>
        /// 配置节点名（根级）。README/注释里提到的就是它。
        /// </summary>
        public const string ConfigPath = "AppCode";

        /// <summary>
        /// 兼容写法：也接受写在 <c>BaseCore</c> 段里（<c>BaseCore:AppCode</c>），与 <see cref="ConfigPath"/> 二选一即可。
        /// </summary>
        public const string SectionConfigPath = "BaseCore:AppCode";

        /// <summary>规范化后的最大长度（含冒号前的前缀本体）</summary>
        private const int MaxCodeLength = 32;

        private static readonly object SyncRoot = new();

        private static string? _prefix;
        private static bool _resolved;

        /// <summary>
        /// 键前缀，形如 <c>PMCase:</c>；未配置 AppCode 时是空串。
        /// </summary>
        public static string Prefix
        {
            get
            {
                if (_resolved)
                {
                    return _prefix!;
                }

                lock (SyncRoot)
                {
                    if (!_resolved)
                    {
                        _prefix = BuildPrefix(ResolveRaw());
                        _resolved = true;
                    }
                }

                return _prefix!;
            }
        }

        /// <summary>
        /// 是否启用了应用前缀。
        /// </summary>
        public static bool Enabled => Prefix.Length > 0;

        /// <summary>
        /// 规范化后的应用编码（不含结尾冒号），例如 <c>PMCase</c>；未配置时是空串。
        /// </summary>
        public static string AppCode
        {
            get
            {
                var prefix = Prefix;
                return prefix.Length == 0 ? string.Empty : prefix[..^1];
            }
        }

        /// <summary>
        /// 给 Redis 键/频道加应用前缀。未配置 AppCode 或键已是该前缀开头时原样返回（幂等）。
        /// </summary>
        /// <param name="key">原始键</param>
        public static string Scope(string? key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return key ?? string.Empty;
            }

            var prefix = Prefix;
            if (prefix.Length == 0 || key!.StartsWith(prefix, StringComparison.Ordinal))
            {
                return key!;
            }

            return prefix + key;
        }

        /// <summary>
        /// 给 Redis 通配模式加应用前缀（SCAN 用）。<paramref name="pattern"/> 为 <c>*</c> 时返回 <c>{前缀}*</c>。
        /// </summary>
        /// <param name="pattern">原始模式</param>
        public static string ScopePattern(string? pattern) => Scope(string.IsNullOrEmpty(pattern) ? "*" : pattern);

        /// <summary>
        /// 重新读取配置（配置热重载、测试切换 AppCode 时用）。
        /// </summary>
        public static void Reset()
        {
            lock (SyncRoot)
            {
                _resolved = false;
                _prefix = null;
            }
        }

        /// <summary>
        /// 读取原始配置值：先看根级 <c>AppCode</c>，没有再退回 <c>BaseCore:AppCode</c>。
        /// </summary>
        private static string? ResolveRaw()
        {
            var raw = ConfigAccessor.Get<string>(ConfigPath);
            return string.IsNullOrWhiteSpace(raw) ? ConfigAccessor.Get<string>(SectionConfigPath) : raw;
        }

        /// <summary>
        /// 由原始配置值算出前缀（<c>{code}:</c>）；空值返回空串。
        /// </summary>
        public static string BuildPrefix(string? raw)
        {
            var code = Normalize(raw);
            return code.Length == 0 ? string.Empty : code + ":";
        }

        /// <summary>
        /// 规范化 AppCode：只保留字母/数字/下划线/连字符，其余字符（空格、冒号、中文等）折叠成单个连字符，
        /// 去掉首尾连字符，最长 32 字符。<b>不做大小写转换</b>——Redis 键区分大小写，改了大小写等于换一套键。
        /// </summary>
        /// <param name="raw">原始配置值</param>
        public static string Normalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(raw!.Length);
            var lastWasDash = false;

            foreach (var ch in raw.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-')
                {
                    builder.Append(ch);
                    lastWasDash = false;
                }
                else if (!lastWasDash)
                {
                    builder.Append('-');
                    lastWasDash = true;
                }

                if (builder.Length >= MaxCodeLength)
                {
                    break;
                }
            }

            var text = builder.ToString();

            // 截断后可能在尾部留下 '-'，统一去掉（避免出现 "PMCase-:" 这种尾巴）
            return text.Trim('-');
        }
    }
}
