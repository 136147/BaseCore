using BaseCore.DBCore.Model.Base;
using Furion;
using Furion.FriendlyException;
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
                // 全量查询（不分页的树/下拉）同样要有个稳定顺序，否则每次刷新行的先后都可能变
                return ApplyOrderBy(query, BuildOrderByModels<TQuery>(search, ignoreOrderParams: true));
            }

            ValidateSearchFields<TQuery>(search);

            // 传实体类型：让条件值按列的真实类型转换（数字列不能拿字符串去比较）
            var conditions = search.ToConditionalModels(typeof(TQuery));
            if (conditions.Any())
            {
                dynamic dynQuery = query;
                dynQuery = dynQuery.Where(conditions);
                query = dynQuery;
            }

            return ApplyOrderBy(query, BuildOrderByModels<TQuery>(search, ignoreOrderParams: false));
        }

        /// <summary>
        /// 组装最终的 ORDER BY：先按请求里的排序字段（用户点表头点出来的），
        /// 再追加主键倒序作为“决胜列”。
        /// </summary>
        /// <remarks>
        /// 两条规则：
        /// 1) 没传排序时也按主键倒序——网格默认应该“新建的在最上面”，
        ///    依赖数据库自然顺序的话，插入顺序、UPDATE 后的物理位置都会让列表顺序莫名其妙；
        /// 2) 用户排序时把主键放到最后，保证同类值（同一状态、同一天）的行在分页之间顺序稳定，
        ///    否则 PostgreSQL 对 ORDER BY 里没出现的列不保证顺序，翻页会看到重复/丢行。
        /// </remarks>
        private static List<OrderByModel> BuildOrderByModels<TQuery>(BaseSearch search, bool ignoreOrderParams)
        {
            var orderByModels = ignoreOrderParams ? new List<OrderByModel>() : search.ToOrderByModels();

            // 不是所有查询对象都有 Id（联表查询 / 视图投影），没有就跳过，不能硬拼一个不存在的列
            if (HasOrderableColumn<TQuery>("Id"))
            {
                orderByModels.Add(new OrderByModel
                {
                    FieldName = "Id",
                    OrderByType = OrderByType.Desc
                });
            }

            return orderByModels;
        }

        /// <summary>
        /// 判断查询实体上是否有可作为排序键的列（可写、非导航属性、未被 [SugarColumn(IsIgnore=true)] 排除）
        /// </summary>
        private static bool HasOrderableColumn<TQuery>(string filedName)
        {
            var entityTypes = typeof(TQuery).IsGenericType
                ? typeof(TQuery).GetGenericArguments()
                : new[] { typeof(TQuery) };

            return entityTypes.Any(t => t.IsClass && HasWritableColumn(t, filedName));
        }

        /// <summary>
        /// 把排序模型贴到查询上（SqlSugar 的 OrderBy(List&lt;OrderByModel&gt;)）
        /// </summary>
        private static TQuery ApplyOrderBy<TQuery>(TQuery query, List<OrderByModel> orderByModels)
        {
            if (query is null || orderByModels.Count == 0)
            {
                return query;
            }

            dynamic dynQuery = query;
            dynQuery = dynQuery.OrderBy(orderByModels);
            return dynQuery;
        }

        /// <summary>
        /// 动态条件里禁止出现的字段：内部列 / 鉴权相关列，不允许由请求体指定
        /// </summary>
        private static readonly HashSet<string> ForbiddenSearchFields = new(StringComparer.OrdinalIgnoreCase)
        {
            "Password",
            "Salt",
            "IsDeleted",
        };

        /// <summary>
        /// 校验客户端传入的动态查询字段：
        /// 1) 必须是实体上真实存在、可写的普通列（挡住导航属性/计算属性/表里没有的字段）；
        /// 2) 不允许 Password / Salt / IsDeleted 这类内部列参与过滤（防止按未暴露字段做探测）；
        /// 3) 不接受表别名条件（tableAs）——动态查询没有别名，放行只会把 500 伪装成"查不到数据"。
        /// </summary>
        private static void ValidateSearchFields<TQuery>(BaseSearch search)
        {
            var fields = search?.QueryParams?.FiledParams;
            if (fields is not { Count: > 0 })
            {
                return;
            }

            var entityTypes = typeof(TQuery).IsGenericType
                ? typeof(TQuery).GetGenericArguments()
                : Type.EmptyTypes;

            foreach (var field in fields)
            {
                var filedName = field.FiledName?.Trim();
                if (string.IsNullOrWhiteSpace(filedName))
                {
                    continue;
                }

                if (ForbiddenSearchFields.Contains(filedName))
                {
                    throw Oops.Err(400, $"不支持按字段 {filedName} 查询");
                }

                // 表别名条件（tableAs）当前不可用：动态查询的 SqlSugar 条件模型里没有别名概念，
                // 生成出来的 "u.UserName" 会直接落到 SQL 上，而现有查询都没 .AS("u")，
                // 运行时必然 SQL 报错（表现为 500）。这里明确拒绝，避免把 500 当成"查询没结果"。
                if (!string.IsNullOrWhiteSpace(field.TableAs))
                {
                    throw Oops.Err(400, $"查询不支持表别名条件：{field.TableAs}.{filedName}");
                }

                if (!entityTypes.Any(t => HasWritableColumn(t, filedName)))
                {
                    throw Oops.Err(400, $"不支持的查询字段：{filedName}");
                }
            }
        }

        /// <summary>
        /// 判断类型上是否真实存在可写的列（排除导航属性、只读计算属性）
        /// </summary>
        private static bool HasWritableColumn(Type? type, string filedName)
        {
            if (type == null)
            {
                return false;
            }

            var property = type.GetProperty(filedName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property == null || property.GetSetMethod() == null)
            {
                return false;
            }

            // 导航属性（实体类型/集合类型）不是列
            var propertyType = property.PropertyType;
            if (propertyType != typeof(string) && !propertyType.IsValueType)
            {
                return false;
            }

            return property.GetCustomAttribute<SugarColumn>() == null
                   || property.GetCustomAttribute<SugarColumn>()!.IsIgnore == false;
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
