using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 消息模板：一条模板描述「用什么标题/正文、参数怎么填、点了跳到哪」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 模板占位符用 <c>{参数名}</c>，由 <c>MessageTemplateRenderer</c> 按调用方传入的参数字典替换；
    /// 调用方没传的参数保持原样（便于在界面上看出模板缺哪个字段），不会静默变成空串。
    /// </para>
    /// <para>
    /// <see cref="BaseCode.Code"/> 是模板编码（如 <c>msg.tenant.audit</c>），订阅按模板挂；
    /// 「什么动作触发它」由 <see cref="ActionCode"/>/<see cref="ActionCodes"/> 决定（按钮动作权限码）。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_MESSAGE_TEMPLATE", IsCreateTableFiledSort = true)]
    public class SysMessageTemplate : BaseCode
    {
        /// <summary>标题模板（支持 {参数} 占位）</summary>
        [SugarColumn(ColumnDescription = "标题模板", Length = 200, IsNullable = false)]
        public string TitleTemplate { get; set; } = string.Empty;

        /// <summary>正文模板（支持 {参数} 占位，换行用 \n）</summary>
        [SugarColumn(ColumnDescription = "正文模板", ColumnDataType = "text", IsNullable = true)]
        public string? ContentTemplate { get; set; }

        /// <summary>参数说明（JSON 对象：参数名 → 说明，供调用方与界面参考）</summary>
        [SugarColumn(ColumnDescription = "参数说明", ColumnDataType = "text", IsNullable = true)]
        public string? ParamsSchema { get; set; }

        /// <summary>点击通知后跳转的后台路径（如 /admin/plat/tenant-audit）</summary>
        [SugarColumn(ColumnDescription = "跳转路径", Length = 200, IsNullable = true)]
        public string? LinkPath { get; set; }

        /// <summary>跳转附带的查询串（如 keyword={tenantCode}，跳转后由页面回填查询框）</summary>
        [SugarColumn(ColumnDescription = "跳转查询", Length = 300, IsNullable = true)]
        public string? LinkQuery { get; set; }

        /// <summary>内置模板（随程序升级幂等补齐；界面上不允许删除）</summary>
        [SugarColumn(ColumnDescription = "是否内置", IsNullable = false)]
        public bool IsSystem { get; set; }

        /// <summary>分组（界面上的分类展示，如 系统 / 租户 / 菜单）</summary>
        [SugarColumn(ColumnDescription = "分组", Length = 50, IsNullable = true)]
        public string? Category { get; set; }

        /// <summary>
        /// 绑定的按钮动作（权限码，如 <c>plat_tenant:add</c>；空 = 只能按主题/模板编码发送）。
        /// </summary>
        /// <remarks>
        /// 订阅只选模板，模板再绑定「哪个按钮动作」。业务动作发生后统一发
        /// <c>ActionCode</c>，消息中心按它找模板、再找订阅了该模板的人，
        /// 因此新增一个按钮通知只需要配模板，不用改业务代码里的主题常量。
        /// </remarks>
        [SugarColumn(ColumnDescription = "按钮动作", Length = 100, IsNullable = true)]
        public string? ActionCode { get; set; }

        /// <summary>
        /// 绑定的多个按钮动作（JSON 数组，如 <c>["plat_tenant:enable","plat_tenant:disable"]</c>；空 = 只认 ActionCode）。
        /// </summary>
        /// <remarks>
        /// 审批流这类「同一条通知要覆盖多个按钮动作」的场景用这个字段：
        /// 消息中心按动作码匹配时 <see cref="ActionCode"/> 与 <see cref="ActionCodes"/> 任一命中即可，
        /// 界面上的多选结果统一写这里，<see cref="ActionCode"/> 保留首项以兼容旧数据与旧查询。
        /// </remarks>
        [SugarColumn(ColumnDescription = "按钮动作列表", ColumnDataType = "text", IsNullable = true)]
        public string? ActionCodes { get; set; }
    }
}
