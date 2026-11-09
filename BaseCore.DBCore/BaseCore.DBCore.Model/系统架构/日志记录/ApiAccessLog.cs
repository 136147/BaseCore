using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 接口访问日志记录表
    /// </summary>
    [SugarTable("API_ACCESS_LOG", IsCreateTableFiledSort = true)]
    public class ApiAccessLog : BaseEntity
    {
        /// <summary>
        /// 请求方法
        /// </summary>
        [SugarColumn(ColumnDescription = "请求方法", Length = 10)]
        public string? Method { get; set; }

        /// <summary>
        /// 请求路径
        /// </summary>
        [SugarColumn(ColumnDescription = "请求路径", Length = 300)]
        public string? Path { get; set; }

        /// <summary>
        /// 响应状态码
        /// </summary>
        [SugarColumn(ColumnDescription = "响应状态码")]
        public int StatusCode { get; set; }

        /// <summary>
        /// 耗时（毫秒）
        /// </summary>
        [SugarColumn(ColumnDescription = "耗时（毫秒）")]
        public long DurationMs { get; set; }

        /// <summary>
        /// 客户端 IP
        /// </summary>
        [SugarColumn(ColumnDescription = "客户端 IP", Length = 64)]
        public string? ClientIp { get; set; }

        /// <summary>
        /// 操作用户账号
        /// </summary>
        [SugarColumn(ColumnDescription = "操作用户账号", Length = 64)]
        public string? UserCode { get; set; }

        /// <summary>
        /// 访问该接口所用的 API Token 编码（只有令牌调用才有值）。
        /// 令牌可能被重新生成或停用，历史日志靠这个编码仍能查到是哪个外部系统调过，
        /// 所以编码单独存一列，不从令牌表关联出来。
        /// </summary>
        [SugarColumn(ColumnDescription = "访问令牌编码", Length = 80, IsNullable = true)]
        public string? TokenCode { get; set; }

        /// <summary>
        /// 访问该接口所用的 API Token 名称（签发时填的那个名字，快照存下来）。
        /// 光看编码（cdp_iflog_xxx）不知道是哪个对接方，日志页要能直接看出「谁在调」，
        /// 所以和编码一样在写入时快照，令牌改名/删除都不影响历史日志。
        /// </summary>
        [SugarColumn(ColumnDescription = "访问令牌名称", Length = 80, IsNullable = true)]
        public string? TokenName { get; set; }
    }
}
