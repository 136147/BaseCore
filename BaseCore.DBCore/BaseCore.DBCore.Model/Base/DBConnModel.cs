using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model.Base
{
    /// <summary>
    /// DB连接模型类
    /// </summary>
    public class DBConnModel
    {
        /// <summary>
        /// 连接别名 / 编码（可选）
        /// </summary>
        /// <remarks>
        /// <c>ConfigId</c> 优先用这个值；为空时回退 <see cref="Tenant"/>，保证老配置零改动。
        /// 之所以要单独留一个字段：<see cref="Tenant"/> 语义上是“这条连接属于哪个租户”，
        /// 而连接别名只是“SqlSugar 用哪个名字找连接”，两者在“一个租户多库 / 多个租户共库”场景下并不相同。
        /// </remarks>
        public string? Code { get; set; }

        /// <summary>
        /// 租户（如果是多租户环境，可以用来区分不同租户的连接信息）
        /// </summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>
        /// 实际使用的连接别名：<see cref="Code"/> 为空回退 <see cref="Tenant"/>
        /// </summary>
        public string ConfigId => string.IsNullOrWhiteSpace(Code) ? Tenant : Code!;

        /// <summary>
        /// 字符串
        /// </summary>
        public string ConnectionString { get; set; } = string.Empty;

        /// <summary>
        /// 数据库类型
        /// </summary>
        public string DBType { get; set; } = string.Empty;

        public DbType DbType
        {
            get
            {
                return DBConnType.GetDbType(DBType);
            }

        }
    }

    /// <summary>
    /// 数据库类型
    /// </summary>
    public static class DBConnType
    {
        /// <summary>
        /// SqlServer
        /// </summary>
        public const string SqlServer = "SqlServer";

        /// <summary>
        /// MySql
        /// </summary>
        public const string MySql = "MySql";

        /// <summary>
        /// Oracle
        /// </summary>
        public const string Oracle = "Oracle";

        /// <summary>
        /// PostgreSQL
        /// </summary>
        public const string PostgreSQL = "PostgreSQL";

        /// <summary>
        /// 获取数据库类型枚举
        /// </summary>
        /// <param name="dbType"></param>
        /// <returns></returns>
        /// <exception cref="NotSupportedException"></exception>
        public static DbType GetDbType(string dbType)
        {
            return dbType switch
            {
                SqlServer => DbType.SqlServer,
                MySql => DbType.MySql,
                Oracle => DbType.Oracle,
                PostgreSQL => DbType.PostgreSQL,
                _ => throw new NotSupportedException($"不支持的数据库类型: {dbType}")
            };
        }

    }

}
