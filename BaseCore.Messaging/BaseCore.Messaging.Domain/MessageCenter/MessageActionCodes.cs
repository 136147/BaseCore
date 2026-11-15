using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>
/// 「按钮动作」多值绑定的统一读写工具。
/// </summary>
/// <remarks>
/// <para>
/// 一个模板/订阅可以同时绑定多个按钮动作（审批流这类场景：审核通过、驳回都要发同一条通知）。
/// 多值存 <c>ActionCodes</c>（JSON 数组文本），<c>ActionCode</c> 保留首个动作：
/// 旧数据只有单值、旧查询（列表关键字、订阅回填）也还按 <c>ActionCode</c> 走，两边都兼容。
/// </para>
/// <para>
/// 动作码比较统一忽略大小写（菜单权限码可能被手工改成不同大小写，但语义相同）。
/// 解析时除 JSON 数组外也接受逗号/分号分隔的裸文本，避免手填/老数据解析失败后整条规则失效。
/// </para>
/// </remarks>
public static class MessageActionCodes
{
    /// <summary>把 <c>ActionCode</c> + <c>ActionCodes</c> 拆成去重后的动作码列表（顺序即界面展示顺序）。</summary>
    public static IReadOnlyList<string> Split(string? actionCode, string? actionCodes)
    {
        var list = new List<string>();
        AddToList(list, actionCode);

        if (!string.IsNullOrWhiteSpace(actionCodes))
        {
            var text = actionCodes.Trim();
            try
            {
                var parsed = JsonSerializer.Deserialize<List<string?>>(text);
                if (parsed is not null)
                {
                    foreach (var item in parsed)
                    {
                        AddToList(list, item);
                    }

                    return list;
                }
            }
            catch (JsonException)
            {
                // 不是 JSON：按逗号/分号/空白拆，兼容手填的旧数据
            }

            foreach (var item in text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                AddToList(list, item);
            }
        }

        return list;
    }

    /// <summary>把多动作列表序列化成 JSON 数组（空列表返回 null，库里保持 NULL 而不是 "[]"）。</summary>
    public static string? Join(IEnumerable<string?>? actionCodes)
    {
        if (actionCodes is null)
        {
            return null;
        }

        var list = new List<string>();
        foreach (var code in actionCodes)
        {
            AddToList(list, code);
        }

        return list.Count == 0 ? null : JsonSerializer.Serialize(list);
    }

    /// <summary>动作码是否命中（单值或多值任一相等即命中）。</summary>
    public static bool Matches(string? actionCode, string? actionCodes, string action)
        => Split(actionCode, actionCodes).Contains(action, StringComparer.OrdinalIgnoreCase);

    /// <summary>取第一个动作（写回 <c>ActionCode</c> 用；多值都为空返回 null）。</summary>
    public static string? First(string? actionCode, string? actionCodes)
        => Split(actionCode, actionCodes).FirstOrDefault();

    private static void AddToList(List<string> list, string? value)
    {
        var code = value?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        if (!list.Contains(code, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(code);
        }
    }
}
