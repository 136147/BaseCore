namespace BaseCore
{
    /// <summary>
    /// 导入配置视图（配置 + 字段映射），供界面直接渲染
    /// </summary>
    /// <remarks>
    /// 故意不叫 <c>*OutDto</c>：自检规则要求 <c>*OutDto</c> 必须继承同名实体，
    /// 而这是“配置 + 字段”的合成视图，没有对应实体。
    /// </remarks>
    public class ImportConfigView
    {
        public decimal Id { get; set; }

        public string Code { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Entity { get; set; } = string.Empty;

        public string SheetName { get; set; } = "Sheet1";

        /// <summary>0=主表，1=子表</summary>
        public int Type { get; set; }

        public string? ParentEntity { get; set; }

        public string? ParentField { get; set; }

        public string? ParentMatchField { get; set; }

        public string? ParentKeyTitle { get; set; }

        public string? MatchField { get; set; }

        public bool AllowUpdate { get; set; }

        /// <summary>是否在对应页面显示「模板 / 导出 / 导入」按钮（null 视为显示）</summary>
        public bool? ShowButtons { get; set; }

        /// <summary>是否支持导入（含下载模板、导入模拟）；null 视为支持</summary>
        public bool? ImportEnabled { get; set; }

        /// <summary>是否支持导出；null 视为支持。日志类配置只导出，这两个开关就是用来表达“只有导出”的</summary>
        public bool? ExportEnabled { get; set; }

        public string? Remark { get; set; }

        public List<ImportFieldView> Fields { get; set; } = [];
    }

    /// <summary>导入配置的字段映射视图</summary>
    public class ImportFieldView
    {
        public decimal Id { get; set; }

        public decimal MstId { get; set; }

        public string Column { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public bool Required { get; set; }

        public int OrderNo { get; set; }

        public string? DefaultValue { get; set; }

        /// <summary>
        /// 枚举候选值（形如 <c>0=待审核,1=正常,2=禁用</c>）：
        /// 导入时把 Excel 里的中文名换回数字，导出时把数字换回中文名。
        /// </summary>
        public string? Options { get; set; }

        /// <summary>
        /// 候选值来源：数据字典类型编码（如 <c>USER_STATUS</c>）。有值时 <see cref="Options"/>
        /// 是服务端按字典项展开出来的结果，界面不需要再自己拼。
        /// </summary>
        public string? DictType { get; set; }

        /// <summary>
        /// 导出时是否输出这一列的值。false 表示导出文件里这一列所有行都留空（敏感列，如初始密码）。
        /// </summary>
        public bool ExportEnabled { get; set; } = true;
    }

    /// <summary>按配置编码操作（模板下载/导入/导出）</summary>
    public class ImportConfigRequest
    {
        /// <summary>导入配置编码</summary>
        public string? Code { get; set; }

        /// <summary>
        /// 下载文件里用的名称（菜单名称）：模板叫「用户管理模板.xlsx」，导出叫「用户管理-20261101143000.xlsx」。
        /// 不传时退回配置名称（<c>SYS_IMPORT_CONFIG.Name</c>），再退回配置编码。
        /// </summary>
        public string? Title { get; set; }

        /// <summary>
        /// 导出时的上下文筛选（列名 → 值），由界面把当前「左右结构的选中节点 / 上下结构的选中主表行」等
        /// 固定筛选条件带上来，导出结果就和界面看到的一致；不传则导出全部。
        /// </summary>
        /// <remarks>
        /// 列名按大小写不敏感匹配，主表和子表各自取自己有的列：例如数据字典里右侧网格带
        /// <c>mstId=当前字典类型</c>，主表没有这一列、子表有，于是导出「这本书的字典项 + 它所属的那一条类型」。
        /// 值为空或 <c>0</c>（左右结构未选中任何节点时会传 0）视为「不筛选」。
        /// </remarks>
        public Dictionary<string, string?>? Filters { get; set; }

        /// <summary>
        /// 筛选条件作用的实体（界面网格当前列的实体名，如 <c>SysParam</c>）。
        /// </summary>
        /// <remarks>
        /// 只靠列名猜「这个条件该筛主表还是子表」会猜错：数据字典的主表是字典类型、子表是字典项，
        /// 两张表都有 <c>code</c>/<c>name</c> 时，右侧字典项网格输入的关键字会被错当成「筛类型」。
        /// 界面把当前实体带上来，后端就能确定条件落在哪张表上。
        /// 不传时退回旧的启发式（按「这一列在不在主表导入配置里」判断），保证老调用方行为不变。
        /// </remarks>
        public string? Scope { get; set; }

        /// <summary>导出排序字段（界面点表头排序的那一列）；为空时按创建时间倒序</summary>
        public string? SortField { get; set; }

        /// <summary>导出排序是否倒序</summary>
        public bool? SortDesc { get; set; }
    }

    /// <summary>导入结果</summary>
    public class ImportResult
    {
        /// <summary>读到的主表数据行数</summary>
        public int MasterRows { get; set; }

        /// <summary>读到的子表数据行数</summary>
        public int DetailRows { get; set; }

        /// <summary>新增行数</summary>
        public int Inserted { get; set; }

        /// <summary>更新行数</summary>
        public int Updated { get; set; }

        /// <summary>跳过行数（判重命中但配置为不覆盖）</summary>
        public int Skipped { get; set; }

        /// <summary>错误明细（有错误时整批回滚，不落库）</summary>
        public List<string> Errors { get; set; } = [];

        /// <summary>是否成功（没有错误）</summary>
        public bool Succeeded => Errors.Count == 0;
    }

    /// <summary>导出请求</summary>
    public class ImportExportRequest
    {
        /// <summary>导入配置编码</summary>
        public string? Code { get; set; }
    }
}
