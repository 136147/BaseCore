using System.Text;

namespace BaseCore.Tests;

/// <summary>
/// 把「仓库根目录」找出来，供源码/配置类断言使用。
/// 这些测试跑在 <c>BaseCore.Tests/bin/Debug/net10.0</c>，向上找 <c>BaseCore.slnx</c> 即可定位。
/// </summary>
internal static class TestRepo
{
    private static readonly Lazy<string> RootLazy = new(FindRoot, isThreadSafe: true);

    /// <summary>仓库根目录（含 BaseCore.slnx 的目录）</summary>
    public static string Root => RootLazy.Value;

    /// <summary>拼接仓库内路径</summary>
    public static string Path(params string[] parts) => System.IO.Path.Combine(new[] { Root }.Concat(parts).ToArray());

    /// <summary>仓库内文件是否存在</summary>
    public static bool Exists(params string[] parts) => File.Exists(Path(parts));

    /// <summary>按 UTF-8 读取仓库内文本文件</summary>
    public static string Read(params string[] parts) => File.ReadAllText(Path(parts), Encoding.UTF8);

    /// <summary>按 UTF-8 读取源码目录下全部 .cs（跳过 bin/obj/Furion/SqlSugarCore/测试工程自身）</summary>
    public static IEnumerable<(string RelativePath, string Text)> ReadOwnSource()
    {
        var dirs = new[]
        {
            "BaseCore", "BaseCore.Admin", "BaseCore.Base", "BaseCore.Core",
            "BaseCore.DBCore", "BaseCore.Dependencies", "BaseCore.File",
            "BaseCore.Redis", "BaseCore.SelfTest",
        };

        foreach (var dir in dirs)
        {
            var full = Path(dir);
            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{System.IO.Path.DirectorySeparatorChar}bin{System.IO.Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    || file.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return (System.IO.Path.GetRelativePath(Root, file), File.ReadAllText(file, Encoding.UTF8));
            }
        }
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir is not null)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "BaseCore.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"找不到仓库根目录（从 {AppContext.BaseDirectory} 向上没找到 BaseCore.slnx）");
    }
}
