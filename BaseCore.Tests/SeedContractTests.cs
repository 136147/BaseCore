using System.Text.RegularExpressions;
using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// 菜单种子契约：节点数量、目录/页面构成、按钮节点来源。
/// 读的是 <c>DBInit.cs</c> 源码（<c>InitSysMenu()</c> / <c>InitPlatMenu()</c> 两个种子方法）。
/// 改导航节点后这里要同步更新。
/// （2026-11：业务主数据（Biz*）整体下线；新增「运维管理」分组：系统 24 = 4 个目录 + 20 个页签，
///  平台 18 = 3 个目录 + 15 个页签；平台侧的基础数据页签由 DBSeedService.BaseDataMenus 补，不计入 InitPlatMenu）
/// </summary>
public class SeedContractTests
{
    private static readonly string DbInitSource = StripComments(
        TestRepo.Read("BaseCore.DBCore", "BaseCore.DBCore.Domain", "Method", "DBInit.cs"));

    private static readonly string SysBody = Slice(
        DbInitSource,
        "public static List<SysMenu> InitSysMenu()",
        "private static List<SysMenu> CreateButtons");

    private static readonly string PlatBody = Slice(
        DbInitSource,
        "public static List<PlatMenu> InitPlatMenu()",
        "private static List<PlatMenu> CreatePlatButtons");

    [Fact]
    public void Seed_methods_are_located()
    {
        Assert.NotEqual(SysBody, DbInitSource);
        Assert.NotEqual(PlatBody, DbInitSource);
    }

    [Fact]
    public void System_menu_seed_has_24_nodes_4_dirs_20_tabs()
    {
        var dirs = Regex.Matches(SysBody, @"Type = SysMenuEnum\.Menu").Count;
        var tabs = Regex.Matches(SysBody, @"Type = SysMenuEnum\.Tab").Count;

        Assert.True(dirs == 4, $"系统菜单目录 {dirs} 个（应为 4）");
        // 2026-11：新增「运维管理」分组（sys_ops），系统管理下的定时任务改挂过去，并补任务执行日志 / 在线用户；
        // 同月新增「打印服务」页签（sys_print，AppCode = printhost，指向 PrintHost 的 /print）；
        // 打印服务二期又补两个后台内部页签：打印模板（sys_print_template，/sys/print）与
        // 打印日志（sys_print_log，/sys/print-log）→ 21。
        Assert.True(tabs == 20, $"系统菜单页面 {tabs} 个（应为 20）");
        Assert.True(dirs + tabs == 24, $"系统菜单节点合计 {dirs + tabs} 个（应为 24）");
    }

    [Fact]
    public void Platform_menu_seed_has_20_nodes_3_dirs_17_tabs()
    {
        var dirs = Regex.Matches(PlatBody, @"Type = SysMenuEnum\.Menu").Count;
        var tabs = Regex.Matches(PlatBody, @"Type = SysMenuEnum\.Tab").Count;

        Assert.True(dirs == 3, $"平台菜单目录 {dirs} 个（应为 3）");
        // 2026-11：平台管理新增「联表查询演示」页签（plat_join_demo，/plat/join-demo）→ 15；
        // 同月运维管理新增「文件管理」页签（plat_ops_file，/plat/file）→ 16；
        // 同月运维管理新增「打印模板」页签（plat_ops_print，/plat/ops/print）→ 17
        Assert.True(tabs == 17, $"平台菜单页面 {tabs} 个（应为 17）");
        Assert.True(dirs + tabs == 20, $"平台菜单节点合计 {dirs + tabs} 个（应为 20）");
    }

    [Fact]
    public void System_menu_seed_has_no_button_nodes()
    {
        Assert.DoesNotContain("Type = SysMenuEnum.Button", SysBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Platform_inline_buttons_are_allow_listed()
    {
        var codes = Regex
            .Matches(PlatBody, @"Code = ""(?<code>[a-z0-9_]+)""[\s\S]{0,160}?Type = SysMenuEnum\.Button")
            .Select(m => m.Groups["code"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var allowed = new HashSet<string>(StringComparer.Ordinal) { "plat_api_token_regenerate" };
        var unexpected = codes.Where(x => !allowed.Contains(x)).ToList();

        Assert.True(unexpected.Count == 0, $"平台菜单种子新增了未登记的内联按钮：{string.Join(", ", unexpected)}");
    }

    [Fact]
    public void Biz_master_data_removal_is_wired_into_startup()
    {
        // 业务主数据已整体下线：每次启动靠 RemoveBizMasterData 幂等清理老库残留
        Assert.Contains("RemoveBizMasterData", DbInitSource, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureBizMenus", DbInitSource, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureBizImportConfigs", DbInitSource, StringComparison.Ordinal);
    }

    /// <summary>截取两个标记之间的源码（找不到起点时原样返回整段，由调用方的断言报错）</summary>
    private static string Slice(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return source;
        }

        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        return end > start ? source[start..end] : source[start..];
    }

    /// <summary>去掉行注释与块注释，避免文档里的示例文字混进统计</summary>
    private static string StripComments(string source)
    {
        var sb = new System.Text.StringBuilder(source.Length);

        foreach (var raw in source.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart();
            if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("/*", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            sb.AppendLine(line);
        }

        return sb.ToString();
    }
}
