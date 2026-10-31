using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 分页结果类
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class PagedRes<T>
    {
        /// <summary>
        /// 当前页码
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 每页大小
        /// </summary>
        public int PageSize { get; set; } = 10;

        /// <summary>
        /// 总记录数
        /// </summary>
        public int TotalCount { get; set; }

        /// <summary>
        /// 总页数 (计算属性，根据 TotalCount 和 PageSize 自动算出)
        /// </summary>
        public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);

        /// <summary>
        /// 当前页的数据列表
        /// </summary>
        public List<T> Datas { get; set; } = [];

        /// <summary>
        /// 是否存在上一页
        /// </summary>
        public bool HasPrev => PageIndex > 1;

        /// <summary>
        /// 是否存在下一页
        /// </summary>
        public bool HasNext => PageIndex < TotalPages;

    }
}
