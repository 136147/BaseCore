using Xunit;

namespace BaseCore.Tests;

/// <summary>
/// 应用级 Redis 命名空间（<see cref="AppKeyScope"/>）的纯函数约定。
/// </summary>
/// <remarks>
/// 这些断言守住的是「同机多应用共用一个 Redis 时不会串数据」的前提：
/// 前缀必须可预测、幂等、且不会因为配置里写了个奇怪的值就污染 Redis 键。
/// 真正的隔离效果靠的是各键构造点都调 <c>AppKeyScope.Scope</c>，
/// 那条约定由 <c>BaseCore.SelfTest</c> 的「Redis 键构造点都带应用前缀」用例守。
/// </remarks>
public class AppKeyScopeTests
{
    [Fact]
    public void BuildPrefix_appends_colon_for_non_empty_code()
    {
        Assert.Equal("PMCase:", AppKeyScope.BuildPrefix("PMCase"));
        Assert.Equal("BaseCore:", AppKeyScope.BuildPrefix("  BaseCore  "));
    }

    [Fact]
    public void BuildPrefix_is_empty_when_code_is_blank()
    {
        Assert.Equal("", AppKeyScope.BuildPrefix(null));
        Assert.Equal("", AppKeyScope.BuildPrefix("   "));
        Assert.Equal("", AppKeyScope.BuildPrefix("---"));
    }

    [Fact]
    public void Normalize_keeps_letters_digits_and_limits_length()
    {
        Assert.Equal("p-m-case", AppKeyScope.Normalize(" p/m case!! "));
        Assert.Equal("A1_b-2", AppKeyScope.Normalize("A1_b-2"));
        Assert.Equal(32, AppKeyScope.Normalize(new string('x', 80)).Length);
    }

    [Fact]
    public void Scope_is_idempotent()
    {
        // 回归：同一个键被包裹两次必须与一次相同（各键构造点可能嵌套调用，
        // 例如 LoginCacheService 的 SCAN 模式会拿已经带前缀的 key 再拼通配符）。
        var key = "LoginCache:DEFAULT:1:1";
        var once = AppKeyScope.Scope(key);
        Assert.Equal(once, AppKeyScope.Scope(once));
        Assert.Equal("", AppKeyScope.Scope(null));
    }
}
