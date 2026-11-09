namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 框架分页结果 <c>PagedRes&lt;T&gt;</c> 的界面侧镜像。
    /// </summary>
    /// <remarks>
    /// 界面不引用框架程序集，所以不能直接用 <c>PagedRes&lt;T&gt;</c>；
    /// 这里按 JSON 字段名对齐（camelCase，反序列化用 <c>JsonSerializerDefaults.Web</c>）。
    /// </remarks>
    public sealed class UiPagedResult<T>
    {
        /// <summary>当前页号（从 1 开始）</summary>
        public int PageIndex { get; set; }

        /// <summary>每页条数</summary>
        public int PageSize { get; set; }

        /// <summary>总条数</summary>
        public int TotalCount { get; set; }

        /// <summary>总页数</summary>
        public int TotalPages { get; set; }

        /// <summary>当前页数据</summary>
        public List<T> Datas { get; set; } = new();
    }
}
