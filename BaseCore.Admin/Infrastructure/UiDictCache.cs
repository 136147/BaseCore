using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面字典缓存：按电路（＝一个浏览器页签的登录会话）缓存数据字典候选项
    /// </summary>
    /// <remarks>
    /// 目标：<b>打开页签时一次批量取齐</b>，之后刷新列表、切回页签、重开新增/编辑弹窗都不再请求。
    /// 配合后端的 <c>POST /api/UiDict/Batch</c>（一次收多个字典编码），一个网格页的字典只花一次往返。
    /// <para>
    /// 为什么要按电路缓存而不是全局缓存：字典是租户数据，同一进程里不同租户/不同用户看到的字典可能不同；
    /// 注册成 Scoped（见 <c>BaseCoreAdminExtensions</c>）天然跟着会话走，租户隔离不靠缓存键硬凑。
    /// 另外平台「基础数据」页会用 <see cref="UiApiClient.ActTenantId"/> 借用模板租户身份，
    /// 这种上下文下读到的字典与普通租户请求不同，所以缓存键里带上行动租户，避免串味。
    /// </para>
    /// <para>
    /// 失效：字典维护页保存/删除后调 <see cref="Clear"/>，否则刚改的文案要等重新登录才生效。
    /// </para>
    /// </remarks>
    public sealed class UiDictCache(UiApiClient Api, ILogger<UiDictCache> Logger)
    {
        private readonly Dictionary<string, List<KeyValuePair<string, string>>> Items = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>并发取字典时的串行闸门：一页里多个组件同时要字典，只让第一个真的去请求</summary>
        private readonly SemaphoreSlim Gate = new(1, 1);

        /// <summary>这本字典是否已经在缓存里（含“请求过但没有选项”的情况）</summary>
        public bool Contains(string? code)
        {
            return !string.IsNullOrWhiteSpace(code) && Items.ContainsKey(KeyOf(code!));
        }

        /// <summary>取缓存里的候选项；没缓存过返回空集合（不触发请求）</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Get(string? code)
        {
            if (!string.IsNullOrWhiteSpace(code) && Items.TryGetValue(KeyOf(code!), out var options))
            {
                return options;
            }

            return Array.Empty<KeyValuePair<string, string>>();
        }

        /// <summary>
        /// 一次批量取齐还没缓存的字典（页面首帧调用；已缓存的不会重复请求）
        /// </summary>
        public async Task PrefetchAsync(IEnumerable<string?> codes, CancellationToken cancellationToken = default)
        {
            var pending = Distinct(codes).Where(code => !Items.ContainsKey(KeyOf(code))).ToList();
            if (pending.Count == 0)
            {
                return;
            }

            await Gate.WaitAsync(cancellationToken);
            try
            {
                // 双重检查：排队的第二个调用进来时，第一个可能已经把字典取回来了
                pending = pending.Where(code => !Items.ContainsKey(KeyOf(code))).ToList();
                if (pending.Count == 0)
                {
                    return;
                }

                // 请求里传的是裸编码（不带行动租户前缀），缓存键才带
                var result = await Api.PostAsync<Dictionary<string, List<UiDictOptionData>>>(
                    "/api/UiDict/Batch",
                    new Dictionary<string, object?> { ["codes"] = pending },
                    cancellationToken);

                if (!result.Succeeded || result.Data is null)
                {
                    Logger.LogWarning("批量取数据字典失败：codes={Codes} message={Message}", string.Join(",", pending), result.Message);

                    // 失败也要落缓存：否则每次刷新都会再打一次同样的失败请求。
                    // 字典维护页保存后会 Clear，或者用户重新登录，都能恢复。
                    foreach (var code in pending)
                    {
                        Items[KeyOf(code)] = new List<KeyValuePair<string, string>>();
                    }

                    return;
                }

                foreach (var code in pending)
                {
                    var options = new List<KeyValuePair<string, string>>();
                    if (result.Data.TryGetValue(code, out var data) && data is { Count: > 0 })
                    {
                        foreach (var item in data)
                        {
                            if (string.IsNullOrWhiteSpace(item.Value))
                            {
                                continue;
                            }

                            options.Add(new KeyValuePair<string, string>(
                                item.Value,
                                string.IsNullOrWhiteSpace(item.Label) ? item.Value : item.Label));
                        }
                    }

                    Items[KeyOf(code)] = options;
                }
            }
            finally
            {
                Gate.Release();
            }
        }

        /// <summary>清空缓存（字典维护页保存/删除后调用）</summary>
        public void Clear()
        {
            Items.Clear();
        }

        /// <summary>缓存键：借用了行动租户时带上它，避免和本租户的字典串味</summary>
        private string KeyOf(string code)
        {
            var tenant = Api.ActTenantId?.Trim();
            return string.IsNullOrWhiteSpace(tenant) ? code.Trim() : tenant + "|" + code.Trim();
        }

        private static IEnumerable<string> Distinct(IEnumerable<string?> codes)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var code in codes)
            {
                var trimmed = code?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                if (seen.Add(trimmed!))
                {
                    yield return trimmed!;
                }
            }
        }
    }
}
