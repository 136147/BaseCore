using System;
using System.Collections.Generic;

namespace BaseCore.Admin
{
    /// <summary>
    /// 业务页面的中文页签标题注册表。
    /// </summary>
    /// <remarks>
    /// 外壳算页签标题的顺序是：菜单名 → 内置特例（文件预览 / 报表 / 外部应用）→ 内置兜底表 → 路径串。
    /// 业务页面常常带主键或查询参数（<c>/admin/pm/record/edit?recordId=1</c>），
    /// 而菜单里只有列表页（<c>/admin/pm/record</c>），精确匹配必然落空，
    /// 页签就会显示成 <c>pm/record/edit</c> 这样的英文路径串。
    ///
    /// 菜单不能用来解决这件事：菜单查询只返回「可见」的页签，隐藏行不参与导航。
    /// 所以业务系统在宿主启动时把「路径 → 中文名」登记进来即可，外壳在兜底之前查这张表：
    /// <code>
    /// builder.Services.AddBaseCoreAdmin(o =&gt;
    /// {
    ///     o.PageTitles["/admin/pm/record/edit"] = "医案录入";
    ///     o.PageTitles["/admin/pm/formula/view"] = "方剂组成";
    /// });
    /// </code>
    /// 也支持直接调用 <see cref="Register(string,string?)"/>（静态表进程内共享）。
    /// 路径不区分大小写，末尾的 <c>/</c> 会被忽略。
    /// </remarks>
    public static class UiPageTitles
    {
        private static readonly Dictionary<string, string> Registry = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new();

        /// <summary>登记一个页面的中文页签名；<paramref name="title"/> 为空表示移除该登记。</summary>
        public static void Register(string path, string? title)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var key = Normalize(path);
            lock (Gate)
            {
                if (string.IsNullOrWhiteSpace(title))
                {
                    Registry.Remove(key);
                    return;
                }

                Registry[key] = title.Trim();
            }
        }

        /// <summary>批量登记（空值忽略）。</summary>
        public static void Register(IEnumerable<KeyValuePair<string, string>>? titles)
        {
            if (titles is null)
            {
                return;
            }

            foreach (var pair in titles)
            {
                Register(pair.Key, pair.Value);
            }
        }

        /// <summary>按路径查中文名（不含查询串与锚点）。查不到返回 <c>false</c>。</summary>
        public static bool TryResolve(string? path, out string title)
        {
            title = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var key = Normalize(path);
            lock (Gate)
            {
                if (!Registry.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                {
                    return false;
                }

                title = value;
                return true;
            }
        }

        /// <summary>去掉查询串/锚点、统一成一个以 <c>/</c> 开头、无末尾 <c>/</c> 的路径。</summary>
        private static string Normalize(string path)
        {
            var value = path.Trim();
            var cut = value.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
            {
                value = value[..cut];
            }

            if (!value.StartsWith('/'))
            {
                value = "/" + value;
            }

            value = value.TrimEnd('/');
            return value.Length == 0 ? "/" : value;
        }
    }
}
