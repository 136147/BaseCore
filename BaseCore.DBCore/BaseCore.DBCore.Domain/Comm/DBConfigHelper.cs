using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    public static class DBConfigHelper
    {
        #region 数据库相关配置

        /// <summary>
        /// 是否初始化数据库、表和基础数据
        /// </summary>
        public static bool InitDB => ConfigAccessor.Get<bool>("InitDB");

        /// <summary>
        /// 数据库连接配置
        /// </summary>
        public static List<DBConnModel> DBConfig => ConfigAccessor.Get<List<DBConnModel>>("DBConfig");

        /// <summary>
        /// 取数据库连接配置；缺失或为空时抛出带解决指引的异常（替代之前的空引用）
        /// </summary>
        /// <remarks>
        /// 老行为：<c>DBConfig</c> 缺失时直接 <c>configs.Count</c> 空引用，
        /// 启动日志只有一行 NRE，看不出是“少配了 DBConfig”。
        /// </remarks>
        public static List<DBConnModel> RequireDBConfig()
        {
            var configs = DBConfig;

            if (configs is null || configs.Count == 0)
            {
                throw new InvalidOperationException(
                    "未配置数据库连接：appsettings.json 里缺少非空的 \"DBConfig\" 数组。" +
                    "最小配置示例：" +
                    "\"DBConfig\": [{ \"Tenant\": \"BaseCoreDb\", \"ConnectionString\": \"Server=localhost;Database=BaseCoreDb;User Id=postgres;Password=***;\", \"DbType\": \"PostgreSQL\" }]。" +
                    "只引用 BaseCore 基础类、不需要底座数据表的服务，可把 BaseCore:Schema:Mode 设为 None 并自行注册 SqlSugar。");
            }

            foreach (var item in configs)
            {
                if (string.IsNullOrWhiteSpace(item.ConnectionString))
                {
                    throw new InvalidOperationException(
                        $"DBConfig 中连接 {item.ConfigId} 的 ConnectionString 为空，请补齐连接字符串。");
                }
            }

            return configs;
        }

        /// <summary>
        /// 默认租户
        /// </summary>
        public static string DefaultCode => ConfigAccessor.Get<string>("DefaultCode") ?? "DEFAULT";

        #endregion

    }
}
