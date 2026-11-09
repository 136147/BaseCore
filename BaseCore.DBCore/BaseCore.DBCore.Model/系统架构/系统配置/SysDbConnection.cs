using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 数据库连接（平台 / 租户各自维护的连接配置）
    /// </summary>
    /// <remarks>
    /// 连接字符串<b>落库即加密</b>（AES，密钥取自 appsettings 的 XKey 派生，见 <c>DbConnectionCipher</c>），
    /// 并且这一列带 <see cref="JsonIgnoreAttribute"/>：任何接口（列表 / 详情 / 导出）都不会把它回传前端，
    /// 界面只能看到「服务器地址 + 数据库名」这类用于辨识的元数据。
    /// </remarks>
    [SugarTable("SYS_DB_CONNECTION", IsCreateTableFiledSort = true)]
    public class SysDbConnection : BaseCode
    {
        /// <summary>
        /// 数据库类型（PostgreSQL / MySql / SqlServer / Oracle / SQLite）
        /// </summary>
        [SugarColumn(ColumnDescription = "数据库类型", IsNullable = false, Length = 20, DefaultValue = "PostgreSQL")]
        public string DbType { get; set; } = "PostgreSQL";

        /// <summary>
        /// 服务器地址（从连接字符串里解析出来，仅用于界面辨识）
        /// </summary>
        [SugarColumn(ColumnDescription = "服务器地址", IsNullable = true, Length = 200)]
        public string? Host { get; set; }

        /// <summary>
        /// 数据库名（从连接字符串里解析出来，仅用于界面辨识）
        /// </summary>
        [SugarColumn(ColumnDescription = "数据库名", IsNullable = true, Length = 100)]
        public string? DatabaseName { get; set; }

        /// <summary>
        /// 连接字符串（AES 密文；<b>永不回传前端</b>，编辑时留空表示不修改）
        /// </summary>
        [SugarColumn(ColumnDescription = "连接字符串(密文)", IsNullable = true, Length = 1000)]
        [JsonIgnore]
        public string? ConnectionString { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }

        /// <summary>
        /// 是否默认连接（同一作用域内只保留一条）
        /// </summary>
        [SugarColumn(ColumnDescription = "是否默认", IsNullable = false)]
        public bool IsDefault { get; set; }
    }
}
