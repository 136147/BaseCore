using SqlSugar;

namespace BaseCore
{
    /// <summary>
    /// 导入配置：一行 = 一张 Excel 工作表 ↔ 一个实体的映射
    /// </summary>
    /// <remarks>
    /// 为什么要单独建表而不是写死在代码里：
    /// ① 客户现场经常要“这次只导这三列、那列名字叫别的”，写死就得改代码重新发版；
    /// ② 主子表导入需要知道“子表用哪个字段挂到主表上”（<see cref="ParentField"/>）
    ///    和“子表 Excel 里哪一列是主表的匹配值”（<see cref="ParentKeyTitle"/>），这些都是配置；
    /// ③ 列名、必填、默认值、顺序放在 <see cref="SysImportConfigField"/> 里，界面上直接可视化维护。
    /// </remarks>
    [SugarTable("SYS_IMPORT_CONFIG")]
    public class SysImportConfig : BaseMstCode
    {
        /// <summary>
        /// 实体类名（如 SysOrg / SysUser），按名字在 *.Model.dll 里找 SqlSugar 实体
        /// </summary>
        [SugarColumn(ColumnDescription = "实体类名", Length = 80, IsNullable = false)]
        public string Entity { get; set; } = string.Empty;

        /// <summary>
        /// Excel 工作表名（导入按这个名字取表，导出也用这个名字建表）
        /// </summary>
        [SugarColumn(ColumnDescription = "工作表名", Length = 40, IsNullable = false)]
        public string SheetName { get; set; } = "Sheet1";

        /// <summary>
        /// 表类型：0=主表，1=子表
        /// </summary>
        [SugarColumn(ColumnDescription = "表类型", IsNullable = false)]
        public int Type { get; set; }

        /// <summary>
        /// 子表专用：主表实体类名（导出/模板把两张表放进同一个文件）
        /// </summary>
        [SugarColumn(ColumnDescription = "主表实体", Length = 80, IsNullable = true)]
        public string? ParentEntity { get; set; }

        /// <summary>
        /// 子表专用：本表指向主表的字段（一般是 mstId）
        /// </summary>
        [SugarColumn(ColumnDescription = "父字段", Length = 60, IsNullable = true)]
        public string? ParentField { get; set; } = "mstId";

        /// <summary>
        /// 子表专用：主表用哪个字段做匹配（一般是 code，配合 <see cref="ParentKeyTitle"/> 使用）
        /// </summary>
        [SugarColumn(ColumnDescription = "主表匹配字段", Length = 60, IsNullable = true)]
        public string? ParentMatchField { get; set; } = "code";

        /// <summary>
        /// 子表专用：子表 Excel 里“主表匹配值”这一列的标题
        /// </summary>
        [SugarColumn(ColumnDescription = "主表匹配列标题", Length = 60, IsNullable = true)]
        public string? ParentKeyTitle { get; set; }

        /// <summary>
        /// 导入时的判重字段（一般 code / userCode）：已有则更新（<see cref="AllowUpdate"/> 为真时），没有则新增
        /// </summary>
        [SugarColumn(ColumnDescription = "判重字段", Length = 60, IsNullable = true)]
        public string? MatchField { get; set; } = "code";

        /// <summary>
        /// 判重命中时是否覆盖更新
        /// </summary>
        [SugarColumn(ColumnDescription = "命中即更新", IsNullable = false)]
        public bool AllowUpdate { get; set; } = true;

        /// <summary>
        /// 是否在对应页面显示「模板 / 导出 / 导入」按钮（null 视为显示）。
        /// </summary>
        /// <remarks>
        /// 页面是按实体名自动找配置挂按钮的，所以需要一个开关来关掉个别不需要的入口
        /// （例如数据字典左侧的字典类型树只做导航，不给用户导 Excel）。
        /// 用可空 bool 而不是非空 bool：CodeFirst 增量加列时非空布尔会要求整表有默认值，
        /// 老库上容易失败；null 语义天然等于“沿用默认显示”。
        /// </remarks>
        [SugarColumn(ColumnDescription = "显示导入导出按钮", IsNullable = true)]
        public bool? ShowButtons { get; set; } = true;

        /// <summary>
        /// 是否支持导入（同时决定「模板下载」按钮）：null 视为支持。
        /// </summary>
        /// <remarks>
        /// 和 <see cref="ExportEnabled"/> 配对使用，用来表达“这张表只能导出、不能导入”：
        /// 操作日志、登录日志这类由服务端写入的数据，导入没有业务意义，
        /// 之前只能整页关掉导入导出按钮（<see cref="ShowButtons"/>），连导出也一起没了。
        /// </remarks>
        [SugarColumn(ColumnDescription = "支持导入", IsNullable = true)]
        public bool? ImportEnabled { get; set; } = true;

        /// <summary>
        /// 是否支持导出：null 视为支持。false 时页面不显示「导出」按钮。
        /// </summary>
        [SugarColumn(ColumnDescription = "支持导出", IsNullable = true)]
        public bool? ExportEnabled { get; set; } = true;

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", Length = 200, IsNullable = true)]
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 导入配置的字段映射：Excel 列 ↔ 实体属性
    /// </summary>
    /// <remarks>
    /// <see cref="Column"/> 必须与实体属性名一致（大小写不敏感）：
    /// 导入时用它定位数据库列并做类型转换，导出时用它从查询结果里取值。
    /// </remarks>
    [SugarTable("SYS_IMPORT_CONFIG_FIELD")]
    public class SysImportConfigField : BaseMst
    {
        /// <summary>
        /// 实体属性名
        /// </summary>
        [SugarColumn(ColumnDescription = "实体属性", Length = 60, IsNullable = false)]
        public string Column { get; set; } = string.Empty;

        /// <summary>
        /// Excel 列标题
        /// </summary>
        [SugarColumn(ColumnDescription = "Excel列标题", Length = 60, IsNullable = false)]
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// 是否必填（导入时为空即报错）
        /// </summary>
        [SugarColumn(ColumnDescription = "必填", IsNullable = false)]
        public bool Required { get; set; }

        /// <summary>
        /// 列顺序
        /// </summary>
        [SugarColumn(ColumnDescription = "列顺序", IsNullable = false)]
        public int OrderNo { get; set; }

        /// <summary>
        /// 空值时的默认值
        /// </summary>
        [SugarColumn(ColumnDescription = "默认值", Length = 100, IsNullable = true)]
        public string? DefaultValue { get; set; }

        /// <summary>
        /// 枚举候选值（形如 <c>0=待审核,1=正常,2=禁用,3=锁定</c>）。
        /// 导入时把 Excel 里的中文名换回存储值；导出时把存储值换回中文名；
        /// 留空表示这一列是普通值，按类型直接转换。
        /// </summary>
        [SugarColumn(ColumnDescription = "枚举候选值", Length = 200, IsNullable = true)]
        public string? Options { get; set; }

        /// <summary>
        /// 候选值来源：数据字典类型编码（<c>SYS_PARAM_TYPE.Code</c>，如 <c>USER_STATUS</c>）。
        /// 填了这一列就等于“从数据字典里选候选值”，导入模板的下拉框、导入时的中文名→存储值、
        /// 导出时的存储值→中文名都自动按字典项走，不用再手输 <see cref="Options"/>。
        /// </summary>
        /// <remarks>
        /// 存编码而不是字典类型 Id：导入配置会被整体拷贝给新租户（<c>TenantInitService.CopyImportConfigs</c>），
        /// 主键是雪花号，换租户后 Id 全变，只有编码是跨租户稳定的。
        /// 两列是“二选一”语义：填了 <see cref="DictType"/> 就用字典项覆盖候选值，留空才用手输的 <see cref="Options"/>。
        /// </remarks>
        [SugarColumn(ColumnDescription = "字典类型编码", Length = 60, IsNullable = true)]
        public string? DictType { get; set; }

        /// <summary>
        /// 导出时是否输出这一列的值。
        /// 关掉之后导出文件的这一列仍然保留表头（Excel 列结构不变），但**所有行的值都写成空**，
        /// 用来挡住初始密码这类敏感列（用户信息导出不能把密码明文带出去）。
        /// 默认 true：老配置没有这个字段时按“照常导出”处理。
        /// </summary>
        [SugarColumn(ColumnDescription = "是否导出数据", IsNullable = false, DefaultValue = "true")]
        public bool ExportEnabled { get; set; } = true;

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", Length = 200, IsNullable = true)]
        public string? Remark { get; set; }
    }
}
