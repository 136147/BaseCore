using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 按主键请求体
    /// </summary>
    /// <remarks>
    /// 所有接口统一 POST + 请求体（JSON 对象），不再用 <c>/api/xxx/get/{id}</c> 这种路由段写法。
    /// 好处：前端不必区分"哪个参数走路径、哪个走查询串"，也不用担心 URL 编码与长度；
    /// 需要加字段时直接往类里加，不会因为改路由而破坏老调用方。
    /// </remarks>
    public class IdRequest
    {
        /// <summary>
        /// 主键
        /// </summary>
        public decimal Id { get; set; }
    }

    /// <summary>
    /// 批量主键请求体
    /// </summary>
    public class IdsRequest
    {
        /// <summary>
        /// 主键集合
        /// </summary>
        public List<decimal> Ids { get; set; } = new();
    }

    /// <summary>
    /// 按主表主键请求体（主子表结构里的 mstId）
    /// </summary>
    public class MstIdRequest
    {
        /// <summary>
        /// 主表主键
        /// </summary>
        public decimal MstId { get; set; }
    }

    /// <summary>
    /// 按菜单主键请求体
    /// </summary>
    public class MenuIdRequest
    {
        /// <summary>
        /// 菜单主键
        /// </summary>
        public decimal MenuId { get; set; }
    }

    /// <summary>
    /// 按用户主键请求体
    /// </summary>
    public class UserIdRequest
    {
        /// <summary>
        /// 用户主键
        /// </summary>
        public decimal UserId { get; set; }
    }

    /// <summary>
    /// 按角色主键集合请求体
    /// </summary>
    public class RoleIdsRequest
    {
        /// <summary>
        /// 角色主键集合
        /// </summary>
        public List<decimal> RoleIds { get; set; } = new();
    }

    /// <summary>
    /// 取文件访问地址请求体
    /// </summary>
    public class GetUrlRequest
    {
        /// <summary>
        /// 文件主键
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 预签名有效期（秒），为空则用配置里的默认值
        /// </summary>
        public int? ExpireSeconds { get; set; }
    }

    /// <summary>
    /// 按编码请求体
    /// </summary>
    public class CodeRequest
    {
        /// <summary>
        /// 业务编码（如配置项 code）
        /// </summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>
    /// 批量修改请求体
    /// </summary>
    /// <typeparam name="T">保存对象类型</typeparam>
    public class UpdsRequest<T>
    {
        /// <summary>
        /// 待修改的数据集合
        /// </summary>
        public List<T> Datas { get; set; } = new();
    }
}
