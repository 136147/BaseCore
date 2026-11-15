// MessageChannelNames.cs：渠道编码常量与位掩码 → 中文名。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>渠道/状态中文名（界面与日志共用一份）。</summary>
public static class MessageChannelNames
{
    /// <summary>渠道中文名。</summary>
    public static string Of(int channel) => (MessageChannelType)channel switch
    {
        MessageChannelType.Internal => "站内",
        MessageChannelType.WeCom => "企业微信",
        MessageChannelType.Feishu => "飞书",
        MessageChannelType.DingTalk => "钉钉",
        MessageChannelType.Sms => "短信",
        MessageChannelType.Email => "邮件",
        _ => $"渠道{channel}"
    };

    /// <summary>日志状态中文名。</summary>
    public static string LogStatus(int status) => (MessageLogStatus)status switch
    {
        MessageLogStatus.Pending => "待发送",
        MessageLogStatus.Sending => "发送中",
        MessageLogStatus.Sent => "已发送",
        MessageLogStatus.Failed => "异常",
        MessageLogStatus.Dead => "死信",
        _ => $"状态{status}"
    };

    /// <summary>渠道掩码 → 中文逗号串。</summary>
    public static string Text(int mask)
    {
        var channels = MessageChannelMask.Channels(mask);
        return !channels.Any() ? string.Empty : string.Join("、", channels.Select(c => Of((int)c)));
    }
}

