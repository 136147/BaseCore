using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Model.Base;
using Furion;
using LogHelper;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// 连接初始化类
    /// </summary>
    public static class ConnInit
    {
        /// <summary>
        /// AOP初始化方法，可以在这里设置SqlSugar的AOP事件，例如日志记录、性能监控等
        /// </summary>
        public static IServiceCollection DBAopInit(this IServiceCollection services)
        {
            // StaticConfig.QueryOneToOneEnableDefaultValue = true;

            var connConfigs = GetConnConfigs();

            services.AddSqlSugar(connConfigs, db =>
            {
                // 加上租户查询
                // ⚠️ 这个写法：没有租户ID时，可以查到所有租户的数据
                //db.QueryFilter.AddTableFilter<ITenantInfo>(t =>
                //    string.IsNullOrWhiteSpace(HttpContextHelper.TenantId)
                //        ? true   // 没有租户ID时，返回所有数据（不安全，慎用）
                //        : t.TenantId == HttpContextHelper.TenantId,
                //        QueryFilterProvider.FilterJoinPosition.Where
                //);

                db.QueryFilter.AddTableFilter<IDeleded>(t => !t.IsDeleted, QueryFilterProvider.FilterJoinPosition.Where);

                // 全局配置，对所有数据库连接生效
                db.Aop.OnLogExecuting = (sql, pars) =>
                {
                    string nativeSql = UtilMethods.GetNativeSql(sql, pars);

                    //DbType currentDbType = db.CurrentConnectionConfig.DbType;

                    // 调用 GetSqlString 生成一个接近于真实执行的 SQL 文本，以便调试
                    //string debugSql = UtilMethods.GetSqlString(currentDbType, sql, pars);

                    // 可以获取当前操作的数据库ConfigId
                    var dbId = db.CurrentConnectionConfig.ConfigId;
                    // Console.WriteLine($"[{dbId}] {sql}");
                };

                db.Aop.OnError = (ex) =>
                {
                    var dbId = db.CurrentConnectionConfig.ConfigId;
                    // Console.WriteLine($"[{dbId}] SQL执行错误: {ex.Message}");
                    var errJs = JsonSerializer.Serialize(ex);
                    LogSaveHelper.LogSaveError($"[{dbId}] SQL执行错误: {ex.Message}", errJs);
                };

                // 可以针对不同数据库设置不同的AOP
                // db.GetConnection("db_master").Aop.OnLogExecuting = ...;
            });

            // ✅ 补充注册 IUnitOfWork（加在你自己的代码里）
            services.AddScoped<Furion.DatabaseAccessor.IUnitOfWork, SqlSugarUnitOfWork>();

            return services;
        }

        /// <summary>
        /// 获取连接配置
        /// </summary>
        public static ConnectionConfig[] GetConnConfigs()
        {
            ConnectionConfig[] result = [];

            var configs = DBConfigHelper.DBConfig;
            result = new ConnectionConfig[configs.Count];
            for (int i = 0; i < configs.Count; i++)
            {
                var item = configs[i];
                result[i] = new ConnectionConfig
                {
                    ConfigId = item.Tenant, // 使用租户作为配置ID
                    DbLinkName = item.Tenant,
                    ConnectionString = item.ConnectionString, // 替换为你的连接字符串
                    DbType = item.DbType, // 替换为你的数据库类型
                    IsAutoCloseConnection = true, // 自动关闭连接
                };
            }

            return result;
        }

        /// <summary>
        /// 获取DB实例-CopyNew（要自行释放）
        /// </summary>
        /// <returns></returns>
        public static ISqlSugarClient GetDbNew()
        {
            return App.GetService<ISqlSugarClient>().CopyNew();
        }

    }
}
