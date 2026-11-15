using System.Text;

namespace BaseCore.Core.Middle;

/// <summary>
/// 权限码推导规则：<c>蛇形(控制器名) + ":" + 动作类别</c>，如 <c>SysUser.Add</c> → <c>sys_user:add</c>。
/// </summary>
/// <remarks>
/// <para>
/// 这份规则只有一份：鉴权（<see cref="JwtHandler"/>）与「接口令牌授权范围」的可选清单
/// （<c>SysApiTokenService.GetAvailableApisAsync</c>）都调这里。
/// 两边各写一套的话，界面显示的权限码会和真正校验的权限码对不上 —— 表现为「清单里显示的码授了还是 403」。
/// </para>
/// <para>
/// 动作名前缀到动作类别的映射按前缀长度倒序（保证 <c>Update</c> 先于 <c>Upd</c>、
/// <c>Delete</c> 先于 <c>Del</c>），并且是<b>前缀匹配</b>（<c>GetByIds</c>/<c>UpdStatus</c> 也能落到 list/upd）。
/// </para>
/// </remarks>
public static class PermissionCodeRules
{
    /// <summary>动作名前缀 → 权限码动作类别（按前缀长度倒序）</summary>
    public static readonly (string Prefix, string Verb)[] ActionVerbPrefixes =
        new (string Prefix, string Verb)[]
        {
            ("Get", "list"),
            ("Find", "list"),
            ("Fetch", "list"),
            ("Query", "list"),
            ("List", "list"),
            ("Page", "list"),
            ("Add", "add"),
            ("Create", "add"),
            ("Insert", "add"),
            ("Submit", "add"),
            ("Import", "add"),
            ("Upd", "upd"),
            ("Update", "upd"),
            ("Modify", "upd"),
            ("Save", "upd"),
            ("Set", "upd"),
            ("Sync", "upd"),
            ("Del", "del"),
            ("Delete", "del"),
            ("Remove", "del"),
            ("Purge", "del"),
            ("Clear", "del"),
        }
        .OrderByDescending(x => x.Prefix.Length)
        .ToArray();

    /// <summary>
    /// 大驼峰/帕斯卡命名转蛇形：<c>SysUser</c> → <c>sys_user</c>，<c>SysUserPermission</c> → <c>sys_user_permission</c>
    /// </summary>
    public static string ToSnakeCase(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var current = name[i];
            if (char.IsUpper(current))
            {
                if (i > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(current));
            }
            else
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// 只按约定动词推导；动作名不以任何约定动词开头时返回 <c>null</c>（叫法不规范的业务动作）。
    /// </summary>
    public static string? TryBuildByVerb(string controllerName, string actionName)
    {
        if (string.IsNullOrWhiteSpace(controllerName) || string.IsNullOrWhiteSpace(actionName))
        {
            return null;
        }

        var controller = ToSnakeCase(controllerName);
        foreach (var (prefix, verb) in ActionVerbPrefixes)
        {
            if (actionName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return $"{controller}:{verb}";
            }
        }

        return null;
    }

    /// <summary>
    /// Strict 口径的权限码：约定动词推导不出来时回落 <c>蛇形(控制器):蛇形(动作)</c>。
    /// </summary>
    /// <remarks>「接口令牌授权范围」清单用它显示「这个接口至少要什么权限码」，不随 <c>PermissionMode</c> 漂移。</remarks>
    public static string BuildStrict(string controllerName, string actionName)
        => TryBuildByVerb(controllerName, actionName)
           ?? $"{ToSnakeCase(controllerName)}:{ToSnakeCase(actionName)}";
}
