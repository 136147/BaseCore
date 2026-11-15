using System.Reflection;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// 接口动词约定：所有控制器动作都要「支持 POST」。
/// 没有 <c>[HttpPost]</c> 的动作靠 Furion 的命名约定（Get/Find/Fetch/Query → GET，其余兜底 POST），
/// 所以判定要把约定算进来，否则兜底 POST 的动作（如 <c>AuthController.Session</c>）会被误判。
/// </summary>
public class ControllerVerbTests
{
    private static readonly Assembly[] ControllerAssemblies =
    {
        Assembly.Load("BaseCore.Base.Application"),
        Assembly.Load("BaseCore.File.Application"),
        Assembly.Load("BaseCore.Biz.Application"),
        Assembly.Load("BaseCore.Messaging.Application"),
    };

    /// <summary>唯一允许同时保留 GET 的动作（文件流：浏览器 &lt;img src&gt; 只能发 GET）</summary>
    private static readonly HashSet<string> AllowGet = new(StringComparer.OrdinalIgnoreCase) { "Stream" };

    [Fact]
    public void All_actions_support_post()
    {
        var notPost = new List<string>();

        foreach (var (type, method, verbs) in ScanActions())
        {
            if (verbs.Count == 0)
            {
                if (IsGetByConvention(method.Name))
                {
                    notPost.Add($"{type.Name}.{method.Name}[约定 GET]");
                }

                continue;
            }

            if (!verbs.Contains("POST"))
            {
                notPost.Add($"{type.Name}.{method.Name}[{string.Join("|", verbs)}]");
            }
        }

        Assert.True(notPost.Count == 0, $"以下动作不支持 POST：{string.Join(", ", notPost)}");
    }

    [Fact]
    public void Only_stream_declares_get()
    {
        var unexpected = ScanActions()
            .Where(x => x.Verbs.Contains("GET") && !AllowGet.Contains(x.Method.Name))
            .Select(x => $"{x.Type.Name}.{x.Method.Name}")
            .ToList();

        Assert.True(unexpected.Count == 0, $"除 Stream 外不应声明 GET：{string.Join(", ", unexpected)}");
    }

    [Fact]
    public void Scan_is_not_empty()
    {
        Assert.True(ScanActions().Count > 50, "控制器动作数量异常偏少，检查程序集引用是否漏了");
    }

    private static List<(Type Type, MethodInfo Method, HashSet<string> Verbs)> ScanActions()
    {
        var result = new List<(Type, MethodInfo, HashSet<string>)>();

        foreach (var assembly in ControllerAssemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract || !type.Name.EndsWith("Controller", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (method.IsSpecialName)
                    {
                        continue;
                    }

                    var verbs = method
                        .GetCustomAttributes<HttpMethodAttribute>(inherit: false)
                        .SelectMany(x => x.HttpMethods)
                        .Select(x => x.ToUpperInvariant())
                        .ToHashSet(StringComparer.Ordinal);

                    result.Add((type, method, verbs));
                }
            }
        }

        return result;
    }

    /// <summary>Furion 命名约定里会被映射成 GET 的动作前缀</summary>
    private static bool IsGetByConvention(string actionName)
        => actionName.StartsWith("Get", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Find", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Fetch", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Query", StringComparison.OrdinalIgnoreCase);
}
