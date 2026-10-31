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
        /// 租户（如果是多租户环境，可以用来区分不同租户的连接信息）
        /// </summary>
        public string Tenant { get; set; } = string.Empty;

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
