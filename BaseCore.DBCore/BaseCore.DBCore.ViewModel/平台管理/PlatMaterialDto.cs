namespace BaseCore.DBCore.ViewModel
{
    #region 平台公共数据 · 行业包

    /// <summary>行业包出参</summary>
    public class PlatMaterialIndustryOutDto : PlatMaterialIndustry
    {
    }

    /// <summary>行业包入参</summary>
    public class PlatMaterialIndustrySaveDto : PlatMaterialIndustry
    {
    }

    /// <summary>行业包查询</summary>
    public class PlatMaterialIndustrySearchDto : BaseSearch
    {
    }

    #endregion

    #region 平台公共数据 · 物料分类

    /// <summary>物料分类出参</summary>
    /// <remarks>
    /// <c>ParentName</c> 不是 <c>PLAT_MATERIAL_CATEGORY</c> 的列，是分页之后按 <c>MstId</c> 批量补出来的父分类名称：
    /// 网格「父分类」列显示名称而不是雪花主键（项目规则：列表里的外键列显示名称，不显示主键）。
    /// 因为它是派生值，页面列规格按 <c>custom</c> 类型写——自动「仅显示、不可排序、无筛选入口」。
    /// </remarks>
    public class PlatMaterialCategoryOutDto : PlatMaterialCategory
    {
        /// <summary>父分类名称（派生字段，按 MstId 批量回填；顶级分类为空）</summary>
        public string? ParentName { get; set; }
    }

    /// <summary>物料分类入参</summary>
    public class PlatMaterialCategorySaveDto : PlatMaterialCategory
    {
    }

    /// <summary>物料分类查询</summary>
    public class PlatMaterialCategorySearchDto : BaseSearch
    {
        /// <summary>所属行业（空 = 全部）</summary>
        public string? IndustryCode { get; set; }
    }

    #endregion

    #region 平台公共数据 · 物料

    /// <summary>物料出参</summary>
    /// <remarks>
    /// 列表接口 LEFT JOIN 了物料分类表，把分类名称一起带回来：网格里「分类」列显示名称，不显示主键雪花号。
    /// 联表字段不在 <c>PLAT_MATERIAL</c> 表里，所以它不会被 CodeFirst 建列，也只能靠页面的
    /// <c>QueryColumns</c> 映射成 <c>c.Name</c> 才能当查询条件/排序用（本页就是这么配的）。
    /// </remarks>
    public class PlatMaterialOutDto : PlatMaterial
    {
        /// <summary>分类名称（联表字段：<c>PLAT_MATERIAL_CATEGORY.NAME</c>）</summary>
        public string? CategoryName { get; set; }
    }

    /// <summary>物料入参</summary>
    public class PlatMaterialSaveDto : PlatMaterial
    {
    }

    /// <summary>物料查询</summary>
    public class PlatMaterialSearchDto : BaseSearch
    {
        /// <summary>所属行业（空 = 全部）</summary>
        public string? IndustryCode { get; set; }

        /// <summary>物料分类（0 = 全部）</summary>
        public decimal CategoryId { get; set; }
    }

    #endregion

    #region 平台公共数据 · 物料属性定义

    /// <summary>物料属性定义出参</summary>
    /// <remarks>
    /// 列表接口 LEFT JOIN 了物料分类表，把「限定分类」的名称一起带回来：网格里显示名称，不显示分类主键。
    /// 联表字段不在 <c>PLAT_MATERIAL_ATTR</c> 表里，只能靠页面的 <c>QueryColumns</c> 映射成 <c>c.Name</c>
    /// 才能当表头查询条件 / 排序用（本页就是这么配的）。
    /// </remarks>
    public class PlatMaterialAttrOutDto : PlatMaterialAttr
    {
        /// <summary>限定分类的名称（联表字段：<c>PLAT_MATERIAL_CATEGORY.NAME</c>；分类不限定时为「全部分类」）</summary>
        public string? CategoryName { get; set; }
    }

    /// <summary>物料属性定义入参</summary>
    public class PlatMaterialAttrSaveDto : PlatMaterialAttr
    {
    }

    /// <summary>物料属性定义查询</summary>
    public class PlatMaterialAttrSearchDto : BaseSearch
    {
        /// <summary>所属行业（空 = 全部）</summary>
        public string? IndustryCode { get; set; }
    }

    #endregion

    #region 平台公共数据 · 物料属性值

    /// <summary>物料属性值出参</summary>
    public class PlatMaterialAttrValueOutDto : PlatMaterialAttrValue
    {
    }

    /// <summary>物料属性值入参</summary>
    public class PlatMaterialAttrValueSaveDto : PlatMaterialAttrValue
    {
    }

    /// <summary>物料属性值查询</summary>
    public class PlatMaterialAttrValueSearchDto : BaseSearch
    {
        /// <summary>按物料筛选</summary>
        public decimal MaterialId { get; set; }
    }

    /// <summary>
    /// 物料属性取值 · 加载结果：一个物料的「适用属性定义 + 当前取值」
    /// </summary>
    /// <remarks>
    /// 界面不自己算「该显示哪些属性」——适用判定（行业 / 分类匹配）在服务端做一份，
    /// 页面拿到什么就渲染什么，避免两端各写一套判定后慢慢走偏。
    /// </remarks>
    public class PlatMaterialAttrValueLoadDto
    {
        /// <summary>物料 Id</summary>
        public decimal MaterialId { get; set; }

        /// <summary>物料编码（弹窗标题用）</summary>
        public string? MaterialCode { get; set; }

        /// <summary>物料名称（弹窗标题用）</summary>
        public string? MaterialName { get; set; }

        /// <summary>适用属性（按 OrderNo、Code 排序，未填值的也会带出来）</summary>
        public List<PlatMaterialAttrValueItemDto> Items { get; set; } = [];
    }

    /// <summary>
    /// 物料属性取值 · 单个属性：属性定义 + 当前值
    /// </summary>
    /// <remarks>
    /// 值按类型分列带回来（<c>ValueText</c>/<c>ValueNumber</c>/<c>ValueDate</c>/<c>ValueBool</c>），
    /// 界面按 <c>DataType</c> 取其中一列；「未填」= 该类型的列是 null。
    /// </remarks>
    public class PlatMaterialAttrValueItemDto
    {
        /// <summary>属性 Id</summary>
        public decimal AttrId { get; set; }

        /// <summary>属性编码</summary>
        public string? Code { get; set; }

        /// <summary>属性名称</summary>
        public string? Name { get; set; }

        /// <summary>数据类型：text/number/date/bool/select</summary>
        public string? DataType { get; set; }

        /// <summary>属性单位（自由文本，如 g / mm；物料自己的计量单位不在这里）</summary>
        public string? Unit { get; set; }

        /// <summary>下拉候选值（DataType=select 时由 Options 逗号串拆出来）</summary>
        public List<string> Options { get; set; } = [];

        /// <summary>是否必填</summary>
        public bool IsRequired { get; set; }

        /// <summary>排序号</summary>
        public decimal OrderNo { get; set; }

        /// <summary>文本 / 下拉候选值 / 布尔的原样文本</summary>
        public string? ValueText { get; set; }

        /// <summary>数值</summary>
        public decimal? ValueNumber { get; set; }

        /// <summary>日期</summary>
        public DateTime? ValueDate { get; set; }

        /// <summary>是否</summary>
        public bool? ValueBool { get; set; }
    }

    /// <summary>
    /// 物料属性取值 · 保存请求（一次提交某物料的全部取值）
    /// </summary>
    public class PlatMaterialAttrValueSaveRequest
    {
        /// <summary>物料 Id</summary>
        public decimal MaterialId { get; set; }

        /// <summary>取值项（只提交界面上展示的元素；允许只提交改动的项）</summary>
        public List<PlatMaterialAttrValueItemSaveDto> Items { get; set; } = [];
    }

    /// <summary>
    /// 物料属性取值 · 保存项：值一律按字符串提交，由服务端按属性的 <c>DataType</c> 解析入库
    /// </summary>
    /// <remarks>
    /// 不在入参里带「类型化」的值：前端一旦自己决定落哪一列，
    /// 属性定义改了数据类型就会留下半截在另一列的历史数据。解析只认属性表里的定义。
    /// </remarks>
    public class PlatMaterialAttrValueItemSaveDto
    {
        /// <summary>属性 Id</summary>
        public decimal AttrId { get; set; }

        /// <summary>取值（空 / 全空白 = 清空该项）</summary>
        public string? Value { get; set; }
    }

    #endregion
}
