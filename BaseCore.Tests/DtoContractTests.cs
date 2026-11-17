using System.Reflection;
using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// DTO 契约：<c>*OutDto</c> 必须继承同名实体。
/// 例外的几种「视图模型 / 有意收窄」的类型登记在 <see cref="NonEntityBases"/>，新增例外要写清原因。
/// </summary>
public class DtoContractTests
{
    private static readonly Assembly ViewModelAssembly = Assembly.Load("BaseCore.DBCore.ViewModel");
    private static readonly Assembly ModelAssembly = Assembly.Load("BaseCore.DBCore.Model");

    /// <summary>不继承同名实体的 OutDto（键 = 类型名，值 = 为什么例外）</summary>
    private static readonly Dictionary<string, string> NonEntityBases = new(StringComparer.Ordinal)
    {
        ["UiOnlineUserPageOutDto"] = "分页包装（datas + 在线状态扩展），没有同名实体",
        ["UiOnlineUserOutDto"] = "在线用户行是视图模型（SYS_ONLINE 列 + 会话 TTL 组合），没有单一同名实体",
        ["SysDbConnectionTestOutDto"] = "数据库连接连通性测试结果，不是实体行",
        ["UiRecycleStatusOutDto"] = "垃圾站开关状态，不是实体行",
        ["UiRecycleListOutDto"] = "垃圾站列表行（实体名 + 主键 + 概要），不是实体",
        ["UiRecycleRestoreOutDto"] = "垃圾站恢复结果，不是实体行",
        ["UiRecyclePurgeOutDto"] = "垃圾站物理删除结果，不是实体行",
        ["SysApiTokenOutDto"] = "令牌契约有意收窄：不继承 SysApiToken，避免 SecretHash/Scopes 外泄",
        ["PlatLoginOutDto"] = "平台登录响应（令牌 + 用户信息），不是实体行",
        ["LoginOutDto"] = "租户登录响应（令牌 + 用户信息），不是实体行",
        ["NumberSequenceOutDto"] = "流水号生成结果（规则号 + 生成值），不是实体行",
        ["ReportColumnOutDto"] = "报表查询结果的列描述（字段名 / 显示名 / 是否数值），不是实体行",
        ["SysReportShareOutDto"] = "分享记录 + 报表编码/名称 + 完整分享地址的合成视图，不是实体行（不吐 TenantId/审计列）",
    };

    [Fact]
    public void EveryOutDto_inherits_same_named_entity()
    {
        var entityNames = ModelAssembly.GetTypes()
            .Where(x => x.IsClass && !x.IsAbstract)
            .Select(x => x.Name)
            .ToHashSet(StringComparer.Ordinal);

        var wrong = new List<string>();

        foreach (var dto in ViewModelAssembly.GetTypes()
                     .Where(x => x.IsClass && !x.IsAbstract && x.Name.EndsWith("OutDto", StringComparison.Ordinal)))
        {
            if (NonEntityBases.ContainsKey(dto.Name))
            {
                continue;
            }

            var entityName = dto.Name[..^"OutDto".Length];
            if (!entityNames.Contains(entityName))
            {
                wrong.Add($"{dto.Name}：找不到同名实体 {entityName}");
                continue;
            }

            if (dto.BaseType?.Name != entityName)
            {
                wrong.Add($"{dto.Name} : {dto.BaseType?.Name ?? "<object>"}（应为 {entityName}）");
            }
        }

        Assert.True(wrong.Count == 0, $"以下 OutDto 未继承同名实体：{Environment.NewLine}{string.Join(Environment.NewLine, wrong)}");
    }

    [Fact]
    public void Non_entity_exception_list_has_no_stale_entries()
    {
        var dtoNames = ViewModelAssembly.GetTypes().Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var stale = NonEntityBases.Keys.Where(x => !dtoNames.Contains(x)).ToList();

        Assert.True(stale.Count == 0, $"例外清单里的类型已不存在（删掉对应条目）：{string.Join(", ", stale)}");
    }
}
