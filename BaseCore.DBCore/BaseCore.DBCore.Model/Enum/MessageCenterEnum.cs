using System.ComponentModel;

namespace BaseCore
{
    /// <summary>
    /// 消息发送渠道。
    /// </summary>
    /// <remarks>
    /// 成员名必须是英文标识符：数据字典 <c>MESSAGE_CHANNEL</c> 的编码直接取成员名，
    /// 界面文案取 <see cref="DescriptionAttribute"/>（中文）。
    /// 数值同时用于 <c>SYS_MESSAGE_SUBSCRIPTION.CHANNELMASK</c> 的位掩码（1 &lt;&lt; 数值），
    /// 顺序一经上线不要再调整，否则老数据的掩码含义会整体错位。
    /// </remarks>
    public enum MessageChannelType
    {
        /// <summary>站内信（消息中心，走 SignalR 实时通知）</summary>
        [Description("站内信")]
        Internal = 0,

        /// <summary>企业微信（应用消息或群机器人）</summary>
        [Description("企业微信")]
        WeCom = 1,

        /// <summary>飞书（应用消息或群机器人）</summary>
        [Description("飞书")]
        Feishu = 2,

        /// <summary>钉钉（群机器人）</summary>
        [Description("钉钉")]
        DingTalk = 3,

        /// <summary>短信（通用 HTTP 网关）</summary>
        [Description("短信")]
        Sms = 4,

        /// <summary>邮件（SMTP）</summary>
        [Description("邮件")]
        Email = 5,
    }

    /// <summary>
    /// 消息订阅主体类型。
    /// </summary>
    public enum MessageSubscriberType
    {
        /// <summary>用户订阅（优先级高于角色订阅）</summary>
        [Description("用户")]
        User = 0,

        /// <summary>角色订阅（用户没有直接订阅时按角色聚合）</summary>
        [Description("角色")]
        Role = 1,
    }

    /// <summary>
    /// 消息发送日志状态。
    /// </summary>
    /// <remarks>
    /// 数据字典 <c>MESSAGE_LOG_STATUS</c> 由这个枚举生成（编码 = 成员名、值 = 数字、名称 = Description）。
    /// </remarks>
    public enum MessageLogStatus
    {
        /// <summary>待发送</summary>
        [Description("待发送")]
        Pending = 0,

        /// <summary>发送中</summary>
        [Description("发送中")]
        Sending = 1,

        /// <summary>已发送</summary>
        [Description("已发送")]
        Sent = 2,

        /// <summary>异常（可重试）</summary>
        [Description("异常")]
        Failed = 3,

        /// <summary>死信（重试耗尽，需人工处理）</summary>
        [Description("死信")]
        Dead = 4,
    }

    /// <summary>
    /// 消息渠道位掩码工具。
    /// </summary>
    public static class MessageChannelMask
    {
        /// <summary>全部渠道的掩码。</summary>
        public const int All = (1 << (int)MessageChannelType.Internal)
                                | (1 << (int)MessageChannelType.WeCom)
                                | (1 << (int)MessageChannelType.Feishu)
                                | (1 << (int)MessageChannelType.DingTalk)
                                | (1 << (int)MessageChannelType.Sms)
                                | (1 << (int)MessageChannelType.Email);

        /// <summary>默认只发站内信。</summary>
        public const int InternalOnly = 1 << (int)MessageChannelType.Internal;

        /// <summary>把渠道枚举转成掩码。</summary>
        public static int Of(MessageChannelType channel) => 1 << (int)channel;

        /// <summary>判断掩码里是否包含某个渠道。</summary>
        public static bool Has(int mask, MessageChannelType channel) => (mask & Of(channel)) != 0;

        /// <summary>展开掩码里的全部渠道（按枚举定义顺序）。</summary>
        public static IEnumerable<MessageChannelType> Channels(int mask)
        {
            foreach (var channel in Enum.GetValues<MessageChannelType>())
            {
                if (Has(mask, channel))
                {
                    yield return channel;
                }
            }
        }

        /// <summary>把渠道名（枚举名或数字）解析成渠道，失败返回 null。</summary>
        public static MessageChannelType? Parse(object? value)
        {
            if (value is null)
            {
                return null;
            }

            if (value is MessageChannelType channel)
            {
                return channel;
            }

            if (int.TryParse(value.ToString(), out var number) && Enum.IsDefined(typeof(MessageChannelType), number))
            {
                return (MessageChannelType)number;
            }

            return Enum.TryParse<MessageChannelType>(value.ToString(), ignoreCase: true, out var parsed) ? parsed : null;
        }
    }
}
