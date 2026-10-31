using BaseCore.DBCore.Model.Base;
using Furion;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// SqlSugar扩展
    /// </summary>
    public static class SqlSugarExtensions
    {

        #region 初始化数据库和表

        /// <summary>
        /// 初始化所有带 SugarTable 特性的表
        /// </summary>
        public static void InitTablesWithSugarTables(this ISqlSugarClient db, List<Assembly> assemblys)
        {
            // 1. 创建数据库（如果不存在）
            db.DbMaintenance.CreateDatabase();

            // 获取指定程序集中所有带有 SugarTable 特性的类
            var entityTypes = assemblys.SelectMany(a => a.GetTypes())
                .Where(t => t.IsClass && !t.IsAbstract && t.GetCustomAttribute<SugarTable>() != null)
                .ToArray();

            if (entityTypes != null && entityTypes.Length != 0)
            {
                db.CodeFirst.InitTables(entityTypes);
                Console.WriteLine($"已初始化 {entityTypes.Length} 个表: {string.Join(", ", entityTypes.Select(t => t.Name))}");
            }
            else
            {
                Console.WriteLine("未找到带有 SugarTable 特性的实体类");
            }
        }

        #endregion

        #region 分页查询封装

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static async Task<PagedRes<T>> ToPageListAsync<T>(
            this ISugarQueryable<T> query,
            BaseSearch search, bool retCount = true)
            where T : BaseEntity
        {
            if (search == null)
            {
                search = new BaseSearch();
            }
            // 确保页码有效
            if (search.PageIndex <= 0) search.PageIndex = 1;
            if (search.PageSize <= 0) search.PageSize = 10;

            var totalCount = 0;
            
            if (retCount)
            {
                totalCount = await query.CountAsync(); // 定义总数变量
            }

            // 添加外部的动态条件

            // 执行分页查询：传入页码、每页大小，并获取总记录数
            var items = await query
                .ToPageListAsync(search.PageIndex, search.PageSize);

            return new PagedRes<T>
            {
                PageIndex = search.PageIndex,
                PageSize = search.PageSize,
                TotalCount = totalCount,
                Datas = items
            };
        }

        #endregion

        #region where封装 

        /// <summary>
        /// 核心处理逻辑 - 使用 dynamic 避免重复代码
        /// </summary>
        /// <typeparam name="TQuery"></typeparam>
        /// <typeparam name="TSearch"></typeparam>
        /// <param name="query"></param>
        /// <param name="search"></param>
        /// <returns></returns>
        private static TQuery ApplySearchConditions<TQuery, TSearch>(TQuery query, TSearch search)
            where TSearch : BaseSearch
        {
            if (query == null)
            {
                return query;
            }

            if (search.All)
            {
                return query;
            }

            var conditions = search.ToConditionalModels();
            if (conditions.Any())
            {
                dynamic dynQuery = query;
                dynQuery = dynQuery.Where(conditions);
                query = dynQuery;
            }

            var orderByModels = search.ToOrderByModels();
            if (orderByModels.Any())
            {
                dynamic dynQuery = query;
                dynQuery = dynQuery.OrderBy(orderByModels);
                query = dynQuery;
            }

            return query;
        }

        #region T1-T11

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T> Where<T, TSearch>(
            this ISugarQueryable<T> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2> Where<T, T2, TSearch>(
            this ISugarQueryable<T, T2> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3> Where<T, T2, T3, TSearch>(
            this ISugarQueryable<T, T2, T3> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4> Where<T, T2, T3, T4, TSearch>(
            this ISugarQueryable<T, T2, T3, T4> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5> Where<T, T2, T3, T4, T5, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }


        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6> Where<T, T2, T3, T4, T5, T6, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7> Where<T, T2, T3, T4, T5, T6, T7, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8> Where<T, T2, T3, T4, T5, T6, T7, T8, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9> Where<T, T2, T3, T4, T5, T6, T7, T8, T9, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10> Where<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> Where<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        /// <summary>
        /// 获取分页结果 ，带where条件，快速查询和返回分页数据，避免重复操作
        /// (封装 SqlSugar 原生 ToPageListAsync 方法)
        /// </summary>
        public static ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> Where<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TSearch>(
            this ISugarQueryable<T, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> query,
            TSearch search)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search);
        }

        #endregion

        #endregion

    }
}
