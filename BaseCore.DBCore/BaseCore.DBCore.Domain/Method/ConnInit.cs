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
                // SqlSugar 客户端按请求（Scope）创建，因此这里读到的租户上下文就是本次请求的上下文
                var currentTenantId = HttpContextHelper.TenantId;
                var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;

                db.QueryFilter.AddTableFilter<IDeleded>(t => !t.IsDeleted, QueryFilterProvider.FilterJoinPosition.Where);

                // 租户数据隔离：
                // 1. 只有“带租户上下文且不是平台身份”的请求才加过滤 —— 平台管理员需要跨租户管理；
                // 2. TenantId 为空视为全局数据（菜单、字典等共享配置），任何租户都可见；
                // 3. 后台任务 / 启动初始化没有 HttpContext，currentTenantId 为空，自动不加过滤。
                if (AppSettingsConfigHelper.UseGlobalTenantFilter
                    && !isPlatformUser
                    && !string.IsNullOrWhiteSpace(currentTenantId))
                {
                    db.QueryFilter.AddTableFilter<ITenantInfo>(
                        t => t.TenantId == null || t.TenantId == "" || t.TenantId == currentTenantId,
                        QueryFilterProvider.FilterJoinPosition.Where);
                }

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
