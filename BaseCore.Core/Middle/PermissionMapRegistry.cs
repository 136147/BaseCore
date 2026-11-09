using System.Collections.Concurrent;

namespace BaseCore.Core.Middle
{
    /// <summary>
    /// 「控制器.动作 → 权限码」注册表（运行期可扩展）
    /// </summary>
    /// <remarks>
    /// <see cref="JwtHandler"/> 内置的 <c>CustomActionPermissions</c> 是 <c>private static readonly</c>，
    /// 模块作者（例如 WMS 的 <c>WmsStock.Move</c>）想把自定义动作映射成权限码，只能改底座的源码再重新发版。
    /// 这里提供一个公开注册点：模块在 <c>AddBaseCore</c> 之后调
    /// <code>PermissionMapRegistry.Register("WmsStock.Move", "wms_stock:upd");</code>
    /// 即可参与校验；同一个键后注册的覆盖先注册的（便于宿主改口径）。
    /// <para>
    /// 没注册的动作由 <see cref="JwtHandler"/> 按动词前缀推导；仍推导不出来时，
    /// <c>Security:PermissionMode=Lenient</c>（默认）不校验、<c>Strict</c> 用 <c>控制器:动作</c> 兜底（fail-closed）。
    /// </para>
    /// </remarks>
    public static class PermissionMapRegistry
    {
        private static readonly ConcurrentDictionary<string, string[]> Map = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 注册一个动作需要的权限码（满足任意一个即放行）
        /// </summary>
        /// <param name="actionKey">形如 <c>File.Upload</c>（控制器名.动作名，大小写不敏感）</param>
        /// <param name="codes">权限码，至少一个；传空数组等于移除该键</param>
        public static void Register(string actionKey, params string[] codes)
        {
            if (string.IsNullOrWhiteSpace(actionKey))
            {
                return;
            }

            if (codes is null || codes.Length == 0)
            {
                Map.TryRemove(actionKey, out _);
                return;
            }

            Map[actionKey] = codes.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        /// <summary>
        /// 批量注册
        /// </summary>
        public static void RegisterAll(IEnumerable<KeyValuePair<string, string[]>> mappings)
        {
            if (mappings is null)
            {
                return;
            }

            foreach (var item in mappings)
            {
                Register(item.Key, item.Value);
            }
        }

        /// <summary>
        /// 查一个动作的权限码
        /// </summary>
        public static bool TryGet(string actionKey, out string[] codes)
        {
            codes = Array.Empty<string>();
            return !string.IsNullOrWhiteSpace(actionKey)
                   && Map.TryGetValue(actionKey, out var codes1)
                   && (codes = codes1).Length > 0;
        }

        /// <summary>
        /// 当前全部映射（排查用）
        /// </summary>
        public static IReadOnlyDictionary<string, string[]> Snapshot => new Dictionary<string, string[]>(Map, StringComparer.OrdinalIgnoreCase);
    }
}
