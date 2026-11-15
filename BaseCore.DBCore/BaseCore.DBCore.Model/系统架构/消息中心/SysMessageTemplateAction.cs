using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息模板绑定的按钮动作（子表）：一条模板可以绑多个菜单按钮权限码。
    /// </summary>
    /// <remarks>
    /// 动作独立成子表，后续要加「按动作不同的文案/延迟/优先级」这类扩展时只加列，不动模板主表。
    /// 主表的 <c>ActionCode</c>/<c>ActionCodes</c> 保留为派发用的冗余缓存（第一个动作 + JSON 数组），
    /// 由 <c>MessageTemplateService</c> 在保存动作时同步，派发链路仍读主表列，避免每次事件都去连子表。
    /// </remarks>
    [SugarTable("SYS_MESSAGE_TEMPLATE_ACTION", IsCreateTableFiledSort = true)]
    [SugarIndex("index_{table}_Mst", nameof(SysMessageTemplateAction.MstId), OrderByType.Asc, false)]
    public class SysMessageTemplateAction : BaseEntity
    {
        /// <summary>所属模板 ID（SYS_MESSAGE_TEMPLATE.ID）</summary>
        [SugarColumn(ColumnDescription = "模板ID", IsNullable = false)]
        public decimal MstId { get; set; }

        /// <summary>按钮动作权限码（如 sys_user:add，来自菜单按钮的 PermissionCode）</summary>
        [SugarColumn(ColumnDescription = "按钮动作", Length = 100, IsNullable = false)]
        public string ActionCode { get; set; } = string.Empty;

        /// <summary>排序（按模板里配置的先后顺序展示）</summary>
        [SugarColumn(ColumnDescription = "排序", IsNullable = false)]
        public decimal OrderNo { get; set; }
    }
}
