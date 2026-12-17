namespace BaseCore.Messaging.Domain;

/// <summary>
/// RabbitMQ 名字空间：给队列、交换机、路由键统一加部署单元前缀。
/// </summary>
/// <remarks>
/// <para><b>为什么需要它</b>：一台机器（或一个 RabbitMQ 实例）上跑多套 BaseCore 时，
/// 队列名是「谁先声明谁占坑」的全局资源——两套部署的 <c>basecore.log</c> / <c>basecore.message.dispatch</c>
/// 是同一条队列，消息会被对方抢走并各自 ACK，日志与站内信随机丢。队列名相同还会因为
/// Qos、重试参数不一致而直接让后启动的消费端报 <c>PRECONDITION_FAILED</c>。</para>
/// <para><b>隔离的决定性因素是队列名，不是交换机</b>：交换机只做路由，真正被「抢」的是队列的消费位点。
/// 所以这里三样一起加前缀——队列、交换机、路由键——而不是只改交换机名。</para>
/// <para><b>前缀来源</b>：<c>Messaging:Namespace</c> → 顶层 <c>AppCode</c> → <c>Messaging:AppName</c>，
/// 依次回落；为空时名字保持原样（存量部署与既有队列名完全兼容）。</para>
/// <para><b>为什么不在配置里硬编码前缀</b>：队列名的常量散落在 <see cref="LogQueueNames"/>、
/// <see cref="MessageQueueNames"/> 等「契约」里，写死前缀会让同一份代码
/// 无法既服务单实例部署又服务多实例同机部署；统一在边界（注册消费者、投递消息）翻译一次最省事。</para>
/// </remarks>
public static class MqNaming
{
    /// <summary>名字段之间用点连接，与 RabbitMQ 的 <c>basecore.log</c> 命名风格一致。</summary>
    public const string Separator = ".";

    /// <summary>前缀最长多少字符（AMQP 队列名上限 255，这里只是防止把路径塞进来）。</summary>
    private const int MaxPrefixLength = 40;

    private static volatile string _prefix = string.Empty;

    /// <summary>当前生效的前缀（空字符串 = 不加前缀）。</summary>
    public static string Prefix => _prefix;

    /// <summary>
    /// 初始化前缀（宿主启动时调一次）。非法字符会被替换成 <c>-</c>，
    /// 因为 RabbitMQ 里名字区分大小写但不接受控制字符，而 <c>:</c>、<c>/</c> 这类在管理台上很难看。
    /// </summary>
    public static void Initialize(string? prefix)
    {
        _prefix = Sanitize(prefix);
    }

    /// <summary>给队列名或交换机名加前缀：已带前缀的原样返回，空名原样返回（默认交换机不能加前缀）。</summary>
    public static string Name(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return name ?? string.Empty;
        }

        var prefix = _prefix;
        if (prefix.Length == 0)
        {
            return name;
        }

        if (name.StartsWith(prefix + Separator, StringComparison.Ordinal))
        {
            return name;
        }

        return prefix + Separator + name;
    }

    /// <summary>交换机的别名：空字符串表示 RabbitMQ 默认交换机，必须保持为空。</summary>
    public static string Exchange(string? exchange) => string.IsNullOrEmpty(exchange) ? string.Empty : Name(exchange);

    /// <summary>路由键的别名（语义上就是「目标队列名」，死信走默认交换机时尤其如此）。</summary>
    public static string RoutingKey(string? routingKey) => string.IsNullOrEmpty(routingKey) ? string.Empty : Name(routingKey);

    private static string Sanitize(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(Math.Min(prefix.Length, MaxPrefixLength));
        foreach (var ch in prefix.Trim())
        {
            if (builder.Length >= MaxPrefixLength)
            {
                break;
            }

            builder.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-');
        }

        return builder.ToString().Trim('-');
    }
}
