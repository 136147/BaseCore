using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息订阅的订阅人/角色（子表）：一条订阅（主表 = 一个模板 + 渠道配置）可以挂多个用户或角色。
    /// </summary>
    /// <remarks>
    /// 主表 <c>SYS_MESSAGE_SUBSCRIPTION</c> 现在按「模板」维度一行：模板、渠道掩码、备注、启用状态；
    /// 订阅人放这里，方便后续扩展（比如按订阅人配置不同渠道、免打扰时段）。
    /// 旧数据（每行一个订阅人）由 <c>DBInit</c> 的迁移逻辑拆成主表 + 子表。
    /// </remarks>
    [SugarTable("SYS_MESSAGE_SUBSCRIPTION_TARGET", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Mst", nameof(SysMessageSubscriptionTarget.MstId), OrderByType.Asc, false)]
    public class SysMessageSubscriptionTarget : BaseEntity
    {
        /// <summary>所属订阅 ID（SYS_MESSAGE_SUBSCRIPTION.ID）</summary>
        [SugarColumn(ColumnDescription = "订阅ID", IsNullable = false)]
        public decimal MstId { get; set; }

        /// <summary>订阅主体类型：0 用户 / 1 角色</summary>
        [SugarColumn(ColumnDescription = "订阅主体类型", IsNullable = false)]
        public int SubscriberType { get; set; }

        /// <summary>订阅主体 ID（用户 ID 或角色 ID）</summary>
        [SugarColumn(ColumnDescription = "订阅主体ID", IsNullable = false)]
        public decimal SubscriberId { get; set; }
    }
}
