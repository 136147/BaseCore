using System.Text.RegularExpressions;
using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// 仓库形态契约：打包清单排除宿主、解决方案里只有一个 Web 宿主。
/// 这两条一旦被破坏，「BaseCore 作为可引用底座」的定位就没了（引用方会连坐宿主的 Program.cs / appsettings）。
/// </summary>
public class RepoShapeTests
{
    [Fact]
    public void Nuspec_does_not_pack_the_host_assembly()
    {
        var nuspec = TestRepo.Read("BaseCore", "BaseCore.nuspec");

        var sources = Regex.Matches(nuspec, @"src=""(?<src>[^""]+)""")
            .Select(x => x.Groups["src"].Value)
            .ToList();

        Assert.True(sources.Count >= 10, $"nuspec 收集的程序集只有 {sources.Count} 条，像是被改坏了");

        // 宿主的程序集文件名叫 BaseCore.dll，出现在 BaseCore\bin\... 下；
        // 模块程序集都叫 BaseCore.Xxx.dll，因此「整段等于 BaseCore.dll」的才是宿主。
        var hostEntries = sources
            .Where(x => string.Equals(System.IO.Path.GetFileName(x), "BaseCore.dll", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(hostEntries.Count == 0, $"nuspec 不应收集宿主程序集：{string.Join(", ", hostEntries)}");
    }

    [Fact]
    public void Nuspec_packs_every_module_application()
    {
        var nuspec = TestRepo.Read("BaseCore", "BaseCore.nuspec");

        // nuspec 用通配符收集模块程序集（一个包 = 多个 BaseCore.* 程序集）
        foreach (var pattern in new[] { "BaseCore.Base*.dll", "BaseCore.Core.dll", "BaseCore.DBCore*.dll", "BaseCore.Dependencies.dll", "BaseCore.File*.dll", "BaseCore.Redis*.dll" })
        {
            Assert.Contains(pattern, nuspec, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Only_basecore_jobhost_printhost_and_reporthost_are_web_hosts()
    {
        var projects = EnumerateOwnProjects().ToList();

        var webHosts = projects
            .Where(x => x.Sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.RelativePath.Replace('\\', '/'))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        // 2026-11：定时任务调度独立成 BaseCore.JobHost、打印服务独立成 BaseCore.PrintHost、
        // 报表设计/数据源独立成 BaseCore.ReportHost（三者都自带前后端、可独立部署）；
        // 它们和主宿主 BaseCore 是仅有的四个 Web 宿主，模块 .Application 仍然一律是类库。
        Assert.Equal(
            new[]
            {
                "BaseCore.JobHost/BaseCore.JobHost.csproj",
                "BaseCore.PrintHost/BaseCore.PrintHost.csproj",
                "BaseCore.ReportHost/BaseCore.ReportHost.csproj",
                "BaseCore/BaseCore.csproj"
            },
            webHosts);
    }

    [Fact]
    public void Application_projects_are_libraries_with_aspnetcore_framework_reference()
    {
        var appProjects = EnumerateOwnProjects()
            .Where(x => x.RelativePath.Contains(".Application", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(appProjects);

        foreach (var project in appProjects)
        {
            Assert.DoesNotContain("Program.cs", project.Text, StringComparison.Ordinal);
            Assert.Contains("Microsoft.AspNetCore.App", project.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.NET.Sdk.Web", project.Text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Test_project_is_part_of_the_solution()
    {
        var slnx = TestRepo.Read("BaseCore.slnx");
        Assert.Contains("BaseCore.Tests/BaseCore.Tests.csproj", slnx.Replace('\\', '/'), StringComparison.Ordinal);
    }

    private static IEnumerable<(string RelativePath, string Sdk, string Text)> EnumerateOwnProjects()
    {
        var skip = new[] { "bin", "obj", "Furion", "SqlSugarCore" };

        foreach (var file in Directory.EnumerateFiles(TestRepo.Root, "*.csproj", SearchOption.AllDirectories))
        {
            var relative = System.IO.Path.GetRelativePath(TestRepo.Root, file);
            var segments = relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);

            if (segments.Any(s => skip.Contains(s, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            var sdkMatch = Regex.Match(text, @"<Project\s+Sdk=""(?<sdk>[^""]+)""");

            yield return (relative.Replace('\\', '/'), sdkMatch.Success ? sdkMatch.Groups["sdk"].Value : string.Empty, text);
        }
    }
}
