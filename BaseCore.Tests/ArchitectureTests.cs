using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// 架构约束的源码级守护：这些规则靠代码评审记不住，但破坏后现象很隐蔽
/// （例如鉴权链路偷偷查库、裸 <c>ClearFilter()</c> 漏掉软删条件）。
/// </summary>
public class ArchitectureTests
{
    [Fact]
    public void Auth_pipeline_is_cache_only()
    {
        var jwt = TestRepo.Read("BaseCore.Core", "Middle", "JwtHandler.cs");
        var loginCache = TestRepo.Read("BaseCore.Core", "Service", "Cache", "LoginCacheService.cs");

        // 会话唯一权威是 Redis 登录缓存；JwtHandler 不应回查数据库
        Assert.Contains("GetLoginCacheAsync", jwt, StringComparison.Ordinal);
        Assert.DoesNotContain("SysOnline", StripComments(jwt), StringComparison.Ordinal);
        Assert.DoesNotContain("Queryable<", StripComments(jwt), StringComparison.Ordinal);

        // 登录缓存的读取也必须是纯 Redis
        var readMethod = SliceBetween(loginCache, "GetLoginCacheAsync", "SetLoginCacheAsync");
        Assert.DoesNotContain("Queryable<", StripComments(readMethod), StringComparison.Ordinal);
        Assert.DoesNotContain("Ado.", StripComments(readMethod), StringComparison.Ordinal);
    }

    [Fact]
    public void No_raw_clear_filter_outside_db_scope()
    {
        var offenders = TestRepo.ReadOwnSource()
            .Where(x => !x.RelativePath.EndsWith("DbScope.cs", StringComparison.OrdinalIgnoreCase))
            .Select(x => (x.RelativePath, Hits: StripComments(x.Text).Contains(".ClearFilter(", StringComparison.Ordinal)))
            .Where(x => x.Hits)
            .Select(x => x.RelativePath)
            .ToList();

        Assert.True(offenders.Count == 0,
            $"请改用 DbScope 的四个作用域扩展（IncludingDeleted/ForPlatform/AllScopes/IgnoreAllFilters）：{string.Join(", ", offenders)}");
    }

    [Fact]
    public void DbScope_exposes_the_four_scopes()
    {
        var source = TestRepo.Read("BaseCore.DBCore", "BaseCore.DBCore.Model", "Base", "DbScope.cs");

        foreach (var name in new[] { "IncludingDeleted", "ForPlatform", "AllScopes", "IgnoreAllFilters" })
        {
            Assert.Contains(name, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Service_locator_has_a_single_entry()
    {
        var offenders = TestRepo.ReadOwnSource()
            .Where(x => !x.RelativePath.EndsWith("ServiceResolver.cs", StringComparison.OrdinalIgnoreCase))
            .Select(x => (x.RelativePath, Text: StripComments(x.Text)))
            .Where(x => x.Text.Contains("App.GetService", StringComparison.Ordinal))
            .Select(x => x.RelativePath)
            .ToList();

        Assert.True(offenders.Count == 0, $"服务定位请走 ServiceResolver 或构造注入：{string.Join(", ", offenders)}");
    }

    [Fact]
    public void Configuration_reads_do_not_use_furion_static_app()
    {
        var offenders = TestRepo.ReadOwnSource()
            .Where(x => StripComments(x.Text).Contains("App.GetConfig<", StringComparison.Ordinal))
            .Select(x => x.RelativePath)
            .ToList();

        Assert.True(offenders.Count == 0, $"配置读取请用 ConfigAccessor / IConfiguration（装配阶段静态 App 未初始化会 NRE）：{string.Join(", ", offenders)}");
    }

    [Fact]
    public void Core_does_not_reference_business_modules()
    {
        // Core 是横切层：它只能依赖 DBCore.Domain 里的接口，实现（LoginPermissionCache /
        // OnlineSessionGateway / ApiTokenAuthenticator）都留在 Biz.Domain，方向必须是 Biz → Core。
        // 一旦有人为了图省事把 Biz 引回 Core，这里立刻红。
        var csproj = TestRepo.Read("BaseCore.Core", "BaseCore.Core.csproj");
        Assert.DoesNotContain("BaseCore.Biz", csproj, StringComparison.Ordinal);

        // 源码侧同一约束：横切层的两个热点文件不许再出现业务模块的类型名。
        var jwt = StripComments(TestRepo.Read("BaseCore.Core", "Middle", "JwtHandler.cs"));
        var loginCache = StripComments(TestRepo.Read("BaseCore.Core", "Service", "Cache", "LoginCacheService.cs"));
        Assert.DoesNotContain("SysApiTokenService", jwt, StringComparison.Ordinal);
        Assert.DoesNotContain("ISysApiTokenService", jwt, StringComparison.Ordinal);
        Assert.DoesNotContain("SysOnlineService", loginCache, StringComparison.Ordinal);
    }

    /// <summary>去掉 <c>//</c>、<c>///</c> 行注释与块注释，只留可执行代码</summary>
    private static string StripComments(string source)
    {
        var sb = new System.Text.StringBuilder(source.Length);

        foreach (var raw in source.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart();
            if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal) || line.StartsWith("/*", StringComparison.Ordinal))
            {
                continue;
            }

            var index = line.IndexOf("//", StringComparison.Ordinal);
            sb.AppendLine(index >= 0 ? line[..index] : line);
        }

        return sb.ToString();
    }

    private static string SliceBetween(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"源码里找不到 {startMarker}");

        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        return end > start ? source[start..end] : source[start..];
    }
}
