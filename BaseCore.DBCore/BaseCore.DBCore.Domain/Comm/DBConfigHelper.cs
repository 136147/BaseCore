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
        public static bool InitDB => App.GetConfig<bool>("InitDB");

        /// <summary>
        /// 数据库连接配置
        /// </summary>
        public static List<DBConnModel> DBConfig => App.GetConfig<List<DBConnModel>>("DBConfig");

        /// <summary>
        /// 默认租户
        /// </summary>
        public static string DefaultCode => App.GetConfig<string>("DefaultCode") ?? "DEFAULT";

        #endregion

    }
}
