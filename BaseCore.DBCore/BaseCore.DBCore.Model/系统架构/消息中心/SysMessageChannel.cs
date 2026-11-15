using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息渠道配置：每个渠道一行（平台行 TenantId=PLATFORM 兜底，租户行覆盖）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 渠道行由程序幂等补种，配置内容（Webhook / AppId / SMTP 等）放 <see cref="ConfigJson"/>，
    /// 不同渠道的字段不同，所以不拆成多张表；解析在 <c>MessageChannelConfig</c> 里统一做。
    /// </para>
    /// <para>
    /// 读取顺序：本租户行 → PLATFORM 行。租户配置页写本租户行，平台配置页写 PLATFORM 行。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_MESSAGE_CHANNEL", IsCreateTableFiledSort = true)]
    public class SysMessageChannel : BaseCode
    {
        /// <summary>渠道类型（<see cref="MessageChannelType"/>）</summary>
        [SugarColumn(ColumnDescription = "渠道类型", IsNullable = false)]
        public int ChannelType { get; set; }

        /// <summary>渠道配置（JSON：WebhookUrl/AppId/AppSecret/SmtpHost/…，见 MessageChannelConfig）</summary>
        [SugarColumn(ColumnDescription = "渠道配置", ColumnDataType = "text", IsNullable = true)]
        public string? ConfigJson { get; set; }

        /// <summary>说明（界面上的渠道备注）</summary>
        [SugarColumn(ColumnDescription = "说明", Length = 200, IsNullable = true)]
        public string? Description { get; set; }
    }
}
