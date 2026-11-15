
using BaseCore.DBCore.Model;
using SqlSugar;
using System.Text.Json.Serialization;

namespace BaseCore
{
    /// <summary>
    /// 删除接口
    /// </summary>
    public interface IDeleded
    {
        /// <summary>
        /// 是否删除
        /// </summary>
        [SugarColumn(ColumnDescription = "是否删除", CreateTableFieldSort = -1)]
        public bool IsDeleted { get; set; }
    }

    /// <summary>
    /// 租户接口
    /// </summary>
    public interface ITenantInfo
    {

        /// <summary>
        /// 租户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "租户ID", CreateTableFieldSort = -1)]//数据库与实体不一样设置列名
        public string? TenantId { get; set; }

        /// <summary>
        /// 组织ID
        /// </summary>
        [SugarColumn(ColumnDescription = "组织ID", CreateTableFieldSort = -1)]
        public decimal OrgId { get; set; }

    }

    /// <summary>
    /// 基础类
    /// </summary>
    [SugarIndex("index_{table}_CreateTime", nameof(BaseEntity.CreatedTime), OrderByType.Desc, false)]
    [SugarIndex("index_{table}_UpdatedTime", nameof(BaseEntity.UpdatedTime), OrderByType.Desc, false)]
    public abstract class BaseEntity : IDeleded, ITenantInfo
    {
        /// <summary>
        /// 添加无参构造函数
        /// </summary>
        public BaseEntity() { }

        /// <summary>
        /// ID
        /// </summary>
        [SugarColumn(IsPrimaryKey = true, CreateTableFieldSort = -1)]
        public decimal Id { get; set; }

        /// <summary>
        /// 租户ID
        /// </summary>
        [SugarColumn(ColumnDescription = "租户ID", CreateTableFieldSort = -1, IsNullable = true)]
        public virtual string? TenantId { get; set; }

        /// <summary>
        /// 组织ID
        /// </summary>
        [SugarColumn(ColumnDescription = "组织ID", CreateTableFieldSort = -1)]
        public virtual decimal OrgId { get; set; }

        /// <summary>
        /// 是否删除
        /// </summary>
        [SugarColumn(ColumnDescription = "是否删除", CreateTableFieldSort = -1)]
        [JsonIgnore]
        public virtual bool IsDeleted { get; set; } = false;

        /// <summary>
        /// 是否启用
        /// </summary>
        [SugarColumn(ColumnDescription = "是否启用", IsNullable = false, CreateTableFieldSort = -1)]
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// 创建人ID
        /// </summary>
        [SugarColumn(ColumnDescription = "创建人ID", CreateTableFieldSort = -1)]
        public decimal? CreatedId { get; set; } = 0;

        /// <summary>
        /// 修改人ID
        /// </summary>
        [SugarColumn(ColumnDescription = "修改人ID", CreateTableFieldSort = -1, IsNullable = true)]
        public decimal? UpdatedId { get; set; } = 0;

        /// <summary>
        /// 创建时间
        /// </summary>
        [SugarColumn(ColumnDescription = "创建时间",
            InsertServerTime = true, IsOnlyIgnoreUpdate = true, IsNullable = false, CreateTableFieldSort = -1)]
        public DateTime? CreatedTime { get; set; }

        /// <summary>
        /// 修改时间
        /// </summary>
        [SugarColumn(ColumnDescription = "修改时间",
            UpdateServerTime = true, IsOnlyIgnoreInsert = true, IsNullable = true, CreateTableFieldSort = -1)]
        public DateTime? UpdatedTime { get; set; }

        /// <summary>
        /// 只支持SqlServer或者Oracle  （ row_index ）
        /// 行号 序号
        /// </summary>
        [SugarColumn(IsIgnore = true)]//需要加上
        [JsonIgnore]
        public int RowIndex { get; set; }

        /// <summary>
        /// 扩展1
        /// </summary>
        [SugarColumn(ColumnDescription = "扩展1", CreateTableFieldSort = 999, IsNullable = true
            , Length = 10)]
        [JsonIgnore]
        public virtual string? Att1 { get; set; } = string.Empty;

        /// <summary>
        /// 扩展2
        /// </summary>
        [SugarColumn(ColumnDescription = "扩展2", CreateTableFieldSort = 999, IsNullable = true
            , Length = 10)]
        [JsonIgnore]
        public virtual string? Att2 { get; set; } = string.Empty;

        /// <summary>
        /// 扩展3
        /// </summary>
        [SugarColumn(ColumnDescription = "扩展3", CreateTableFieldSort = 999, IsNullable = true
            , Length = 10)]
        [JsonIgnore]
        public virtual string? Att3 { get; set; } = string.Empty;

        /// <summary>
        /// 数字扩展1
        /// </summary>
        [SugarColumn(ColumnDescription = "数字扩展1", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual decimal? Num1 { get; set; }

        /// <summary>
        /// 数字扩展2
        /// </summary>
        [SugarColumn(ColumnDescription = "数字扩展2", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual decimal? Num2 { get; set; }

        /// <summary>
        /// 数字扩展3
        /// </summary>
        [SugarColumn(ColumnDescription = "数字扩展3", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual decimal? Num3 { get; set; }

        /// <summary>
        /// 日期扩展1
        /// </summary>
        [SugarColumn(ColumnDescription = "日期扩展1", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual DateTime? Date1 { get; set; }

        /// <summary>
        /// 日期扩展2
        /// </summary>
        [SugarColumn(ColumnDescription = "日期扩展2", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual DateTime? Date2 { get; set; }

        /// <summary>
        /// 日期扩展3
        /// </summary>
        [SugarColumn(ColumnDescription = "日期扩展3", CreateTableFieldSort = 999, IsNullable = true)]
        [JsonIgnore]
        public virtual DateTime? Date3 { get; set; }
    }

    /// <summary>
    /// 审计人名称可回填接口
    /// </summary>
    /// <remarks>
    /// 列表查询默认不带 <c>Includes(CreatedUser/UpdatedUser)</c>（泛型基类里拿不到导航属性的表达式），
    /// 所以服务层分页查完后统一按 <c>CreatedId/UpdatedId</c> 批量查一次昵称，再通过这个接口回填到出参。
    /// 出参不是 <see cref="BaseModel"/> 派生时自然跳过。
    /// </remarks>
    public interface IAuditUserName
    {
        /// <summary>
        /// 回填创建人/修改人昵称（空串表示“没有”）
        /// </summary>
        void SetAuditNames(string? createdBy, string? updatedBy);
    }

    /// <summary>
    /// 继承 BaseEntity，加上一些特定导航查询字段
    /// </summary>
    public class BaseModel : BaseEntity, IAuditUserName
    {
        /// <summary>
        /// 创建人
        /// </summary>
        [Navigate(NavigateType.OneToOne, nameof(CreatedId), nameof(SysUser.Id))]
        [JsonIgnore]
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        public SysUser CreatedUser { get; set; }

        /// <summary>服务层回填的创建人昵称（比导航属性优先）</summary>
        [JsonIgnore]
        private string? _createdByName;

        /// <summary>服务层回填的修改人昵称（比导航属性优先）</summary>
        [JsonIgnore]
        private string? _updatedByName;

        /// <summary>
        /// 创建人昵称（列表查询没做导航关联时由服务层批量回填，见 <see cref="IAuditUserName"/>）
        /// </summary>
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        public string? CreatedBy
        {
            get => !string.IsNullOrEmpty(_createdByName)
                ? _createdByName
                : this.CreatedUser?.IsDeleted ?? true ? string.Empty : this.CreatedUser?.NickName;
            set => _createdByName = value;
        }

        /// <summary>
        /// 修改人
        /// </summary>
        [Navigate(NavigateType.OneToOne, nameof(UpdatedId), nameof(SysUser.Id))]
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        [JsonIgnore]
        public SysUser UpdatedUser { get; set; }

        /// <summary>
        /// 修改人昵称
        /// </summary>
        [SugarColumn(IsIgnore = true)]//加IsIgnore
        public string? UpdatedBy
        {
            get => !string.IsNullOrEmpty(_updatedByName)
                ? _updatedByName
                : this.UpdatedUser?.IsDeleted ?? true ? string.Empty : this.UpdatedUser?.NickName;
            set => _updatedByName = value;
        }

        /// <summary>
        /// 回填创建人/修改人昵称（由服务层分页查询后调用）
        /// </summary>
        public void SetAuditNames(string? createdBy, string? updatedBy)
        {
            _createdByName = createdBy;
            _updatedByName = updatedBy;
        }
    }

    /// <summary>
    /// 继承 BaseModel，增加Code,Name字段，适用于大部分主表
    /// 建索引，租户 TenantId + 编码 Code 唯一
    /// </summary>
    [SugarIndex("index_{table}_Code",
            new[] { nameof(BaseCode.Code), nameof(BaseCode.TenantId) },
            new[] { OrderByType.Desc, OrderByType.Desc } ,isUnique: true)]
    public class BaseCode : BaseModel
    {
        /// <summary>
        /// 编码
        /// </summary>
        [SugarColumn(ColumnDescription = "编码", IsNullable = false, Length = 20)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 名称
        /// </summary>
        [SugarColumn(ColumnDescription = "名称", Length = 20, IsNullable = false)]
        public string? Name { get; set; } = string.Empty;

    }

    /// <summary>
    /// 查询基础类
    /// </summary>
    public class BaseSearch
    {
        /// <summary>
        /// 查询页数
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 一页数据量
        /// </summary>
        public int PageSize { get; set; } = 10;

        /// <summary>
        /// 查询参数
        /// </summary>
        public QueryParams QueryParams { get; set; } = new QueryParams();

        /// <summary>
        /// 是否查全部
        /// </summary>
        public bool All { get; set; } = false;

    }

    /// <summary>
    /// 查询类-包含排序等参数
    /// </summary>
    public class QueryParams
    {
        /// <summary>
        /// 条件集合（等值 / 模糊 / 范围 / 集合）。只放条件，不要再用来传排序。
        /// </summary>
        public List<FiledParam> FiledParams { get; set; } = [];

        /// <summary>
        /// 排序字段（独立通道，可带表别名，见 <see cref="SortTableAs"/>）。
        /// </summary>
        /// <remarks>
        /// 以前排序是"塞一条值为空的 FiledParam 进 FiledParams"，与同名条件撞在一起时请求体里会出现
        /// 两条同名列（一条空值当排序、一条带值当条件），既看不出哪条管排序，联表按名字映射时也无法区分。
        /// 现在排序走这三个字段；服务端仍兼容旧的空值识别（<c>ToOrderByModels</c>），老前端不会坏。
        /// </remarks>
        public string SortField { get; set; } = string.Empty;

        /// <summary>
        /// 排序字段所在的表别名（联表页才用，单表留空 → 生成裸列名，行为与以前一致）。
        /// </summary>
        public string SortTableAs { get; set; } = string.Empty;

        /// <summary>
        /// 排序是否倒序（默认倒序：雪花主键倒序 ≈ 最新在前）。
        /// </summary>
        public bool SortDesc { get; set; } = true;
    }

    /// <summary>
    /// 字段参数
    /// </summary>
    public class FiledParam
    {
        /// <summary>
        /// 字段名称
        /// </summary>
        public string FiledName { get; set; } = string.Empty;

        /// <summary>
        /// 表别名
        /// </summary>
        public string TableAs { get; set; } = string.Empty;

        /// <summary>
        /// 这一条是「快捷模糊框」发来的跨列 OR 条件（不是单列过滤）。
        /// </summary>
        /// <remarks>
        /// 列名被翻译成真实列名之后（userName → u.UserName），服务端只靠列名已经认不出它是模糊框；
        /// 联表接口靠这个标记把它单独摘出来，展开成「多列任意命中」。单表接口忽略该标记。
        /// </remarks>
        public bool IsKeyword { get; set; }

        /// <summary>
        /// 字段查询值
        /// </summary>
        public string FiledValue { get; set; } = string.Empty;

        /// <summary>
        /// 是否降序
        /// </summary>
        public bool IsDesc { get; set; } = true;

        /// <summary>
        /// 查询条件类型
        /// </summary>
        public ConditionalType ConditionalType { get; set; } = ConditionalType.Like;

    }

}
