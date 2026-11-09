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
    /// <remarks>
    /// 多租户说明（重要）：
    /// 本框架当前实现的是<b>逻辑隔离</b>——所有租户共用 <c>DBConfig</c> 中的数据库，
    /// 数据靠实体上的 <c>TenantId</c> 列 + 下面的 SqlSugar 全局查询过滤器（<c>ITenantInfo</c>）区分，
    /// <c>SysTenant.DbConnectionString</c> 只是预留字段，不会触发任何连接切换。
    /// 若要做“每租户独立数据库”的物理隔离，需要在此处按租户重建/切换连接
    /// （SqlSugar 的 <c>AddConnection</c> / <c>ChangeDatabase</c>），并同步处理连接池、事务边界与后台任务。
    /// </remarks>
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
                var currentTenantId = HttpContextHelper.DataTenantId;
                var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
                var actTenantId = HttpContextHelper.ActTenantId;

                db.QueryFilter.AddTableFilter<IDeleded>(t => !t.IsDeleted, QueryFilterProvider.FilterJoinPosition.Where);

                // 「基础数据」页：平台管理员带着 X-Act-Tenant 以模板租户身份工作，
                // 这时必须是**严格等值**过滤（不能像普通租户那样把 TenantId 为空/空串的全局行也带出来），
                // 否则基础数据列表里会混进全局行，平台改一条等于改了所有租户。
                if (!string.IsNullOrWhiteSpace(actTenantId))
                {
                    db.QueryFilter.AddTableFilter<ITenantInfo>(
                        t => t.TenantId == actTenantId,
                        QueryFilterProvider.FilterJoinPosition.Where);
                }
                // 租户数据隔离：
                // 1. 只有“带租户上下文且不是平台身份”的请求才加过滤 —— 平台管理员需要跨租户管理；
                // 2. TenantId 为空视为全局数据（菜单、字典等共享配置），任何租户都可见；
                // 3. 后台任务 / 启动初始化没有 HttpContext，currentTenantId 为空，自动不加过滤。
                else if (AppSettingsConfigHelper.UseGlobalTenantFilter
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

            // 连接别名解析：BaseServiceT 用它从 DBConfig 里挑连接（精确匹配 → DefaultCode → 第一个）
            services.AddSingleton<ITenantConnectionResolver, TenantConnectionResolver>();

            return services;
        }

        /// <summary>
        /// 获取连接配置
        /// </summary>
        /// <remarks>
        /// <c>ConfigId</c> 用 <c>DBConfig[].Code</c>（连接别名），为空时回退 <c>Tenant</c>，老配置零改动。
        /// 配置缺失/为空会抛 <see cref="InvalidOperationException"/>（带解决指引），不再空引用崩溃。
        /// </remarks>
        public static ConnectionConfig[] GetConnConfigs()
        {
            var configs = DBConfigHelper.RequireDBConfig();
            var result = new ConnectionConfig[configs.Count];

            for (int i = 0; i < configs.Count; i++)
            {
                var item = configs[i];
                result[i] = new ConnectionConfig
                {
                    ConfigId = item.ConfigId, // 连接别名（Code 为空回退 Tenant）
                    DbLinkName = item.ConfigId,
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
            var db = ServiceResolver.Get<ISqlSugarClient>()
                ?? throw new InvalidOperationException("SqlSugar 未注册，无法获取数据库实例：请调用 AddBaseCoreData()（内部 DBAopInit）。");

            return db.CopyNew();
        }

    }
}
