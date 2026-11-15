using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息订阅（主表）：一个模板一条订阅配置，订阅人/角色放在子表 <see cref="SysMessageSubscriptionTarget"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 历史结构是「一行一个订阅人」，已迁移成主子表：本表的 <see cref="SubscriberType"/>/<see cref="SubscriberId"/>
    /// 只为老数据迁移保留，新写入的订阅行这两列固定为 0。
    /// </para>
    /// <para>
    /// <see cref="ChannelMask"/> 是位掩码（1 &lt;&lt; <see cref="MessageChannelType"/>），默认只勾站内信；
    /// 角色订阅的渠道并集就是该角色下用户能收到的渠道。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_MESSAGE_SUBSCRIPTION", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Tenant_Topic", nameof(SysMessageSubscription.TenantId), OrderByType.Asc, false)]
    [SugarIndex("index_{table}_Template", nameof(SysMessageSubscription.TemplateId), OrderByType.Asc, false)]
    public class SysMessageSubscription : BaseEntity
    {
        /// <summary>[迁移遗留] 旧结构里的订阅主体类型：0 用户 / 1 角色；新数据固定 0</summary>
        [SugarColumn(ColumnDescription = "订阅主体类型", IsNullable = false)]
        public int SubscriberType { get; set; }

        /// <summary>[迁移遗留] 旧结构里的订阅主体 ID；新数据固定 0，订阅人见子表</summary>
        [SugarColumn(ColumnDescription = "订阅主体ID", IsNullable = false)]
        public decimal SubscriberId { get; set; }

        /// <summary>指定用哪个模板组装（订阅页必选；0 = 老数据还没补模板）</summary>
        [SugarColumn(ColumnDescription = "模板ID", IsNullable = false)]
        public decimal TemplateId { get; set; }

        /// <summary>
        /// 订阅的按钮动作（权限码，由模板的 <c>ActionCode</c> 带过来，冗余一份方便查询/展示）。
        /// </summary>
        /// <remarks>
        /// 界面上的「订阅」是按动作配置的：选一个模板（模板绑定某个菜单按钮动作），
        /// 再勾要用的渠道。动作发生后消息中心按 <c>ActionCode</c> 找订阅，而不是靠写死的主题常量。
        /// </remarks>
        [SugarColumn(ColumnDescription = "按钮动作", Length = 100, IsNullable = true)]
        public string? ActionCode { get; set; }

        /// <summary>订阅模板绑定的多个按钮动作（JSON 数组，由模板的 ActionCodes 带过来）</summary>
        [SugarColumn(ColumnDescription = "按钮动作列表", ColumnDataType = "text", IsNullable = true)]
        public string? ActionCodes { get; set; }

        /// <summary>接收渠道位掩码（1 &lt;&lt; MessageChannelType）</summary>
        [SugarColumn(ColumnDescription = "渠道掩码", IsNullable = false)]
        public int ChannelMask { get; set; } = 1;

        /// <summary>备注</summary>
        [SugarColumn(ColumnDescription = "备注", Length = 200, IsNullable = true)]
        public string? Remark { get; set; }
    }
}
