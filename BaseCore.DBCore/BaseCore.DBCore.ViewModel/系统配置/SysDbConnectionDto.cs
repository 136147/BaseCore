using BaseCore.DBCore.Model;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 数据库连接输出 Dto
    /// </summary>
    /// <remarks>
    /// 继承实体即可：<c>SysDbConnection.ConnectionString</c> 带 <c>[JsonIgnore]</c>，
    /// 所以列表 / 详情都拿不到密文，前端也没有可以复制的值。
    /// </remarks>
    public class SysDbConnectionOutDto : SysDbConnection
    {
    }

    /// <summary>
    /// 数据库连接保存 Dto
    /// </summary>
    /// <remarks>
    /// 连接字符串以明文从界面提交到 <see cref="ConnectionStringInput"/>，
    /// 服务层加密后写进实体的 <c>ConnectionString</c> 列；编辑时留空表示「保持原连接串不变」。
    /// </remarks>
    public class SysDbConnectionSaveDto : SysDbConnection
    {
        /// <summary>
        /// 连接字符串（明文输入）：新增必填，编辑留空表示不修改
        /// </summary>
        public string? ConnectionStringInput { get; set; }
    }

    /// <summary>
    /// 数据库连接查询 Dto
    /// </summary>
    public class SysDbConnectionSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// 「测试连接」结果
    /// </summary>
    public class SysDbConnectionTestOutDto
    {
        /// <summary>
        /// 是否连通
        /// </summary>
        public bool Ok { get; set; }

        /// <summary>
        /// 说明（成功是「xx 连接成功」，失败是驱动/数据库返回的原始错误）
        /// </summary>
        public string? Message { get; set; }

        /// <summary>
        /// 建连耗时（毫秒）
        /// </summary>
        public long ElapsedMs { get; set; }
    }
}
