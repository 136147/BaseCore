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
    /// 联表查询的动态条件选项：登记 JOIN 里各表的别名与实体类型。
    /// </summary>
    /// <remarks>
    /// 单表列表不需要它（别名一律为空，行为与以前完全一致）。
    /// 联表接口把别名登记一次之后，动态条件/排序才允许出现 <c>t.Name</c> 这种带表别名的列：
    /// 1) 校验只放行登记过的别名，且列必须是该别名实体的可写列；
    /// 2) 兜底排序（主键倒序）用 <see cref="PrimaryAlias"/> 限定，避免三张表都有 Id 时生成裸 "id" 报 42702；
    /// 3) 最终进 SQL 的标识符一律由「登记过的别名 + 实体属性名」重拼，不回显请求体原文。
    /// </remarks>
    public sealed class JoinQueryOptions
    {
        /// <summary>别名 → 实体类型（忽略大小写）</summary>
        public Dictionary<string, Type> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>主表别名：兜底排序（Id 倒序）挂在这张表上，默认取第一个登记的别名</summary>
        public string PrimaryAlias { get; private set; } = string.Empty;

        /// <summary>按「别名, 实体类型」顺序登记，第一个是主表</summary>
        public static JoinQueryOptions Create(params (string Alias, Type Entity)[] aliases)
        {
            var options = new JoinQueryOptions();
            foreach (var (alias, entity) in aliases)
            {
                options.Add(alias, entity);
            }

            return options;
        }

        /// <summary>追加一张联表的别名</summary>
        public JoinQueryOptions Add(string alias, Type entity)
        {
            var name = alias?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("表别名不能为空", nameof(alias));
            }

            Aliases[name!] = entity ?? throw new ArgumentNullException(nameof(entity));
            if (string.IsNullOrEmpty(PrimaryAlias))
            {
                PrimaryAlias = name!;
            }

            return this;
        }

        /// <summary>指定主表别名（必须已登记）</summary>
        public JoinQueryOptions Primary(string alias)
        {
            var name = alias?.Trim();
            if (string.IsNullOrWhiteSpace(name) || !Aliases.ContainsKey(name!))
            {
                throw new ArgumentException($"未登记的表别名：{alias}", nameof(alias));
            }

            PrimaryAlias = name!;
            return this;
        }

        /// <summary>
        /// 直接从已经 Join 好的查询上读别名与实体，免掉每个接口手写 <see cref="Create"/> 登记一遍。
        /// </summary>
        /// <param name="query">已经 LeftJoin/InnerJoin 过的查询（加入顺序不限）</param>
        /// <param name="primaryEntity">主表实体类型（<c>typeof(T)</c>），用于登记主表别名</param>
        /// <remarks>
        /// 别名不是猜的：SqlSugar 建 JOIN 时就把它们写进了 QueryBuilder——
        /// 主表别名 = <c>QueryBuilder.TableShortName</c>（= 第一个 lambda 参数名，如 u），
        /// 联表别名 = <c>QueryBuilder.JoinQueryInfos[i].ShortName</c>（= 该次 Join 的最后一个 lambda 参数名，如 t/o），
        /// 实体类型也在 <c>JoinQueryInfo.EntityType</c> 上。所以只要写 .WhereJoin(data)，
        /// 别名与主表就不用在业务代码里维护第二份——也就不会出现「lambda 里改名叫 x、白名单里还写 u」的错配。
        /// <para>查询还没 Join（单表）时返回 null，调用方按单表行为走（裸列名、排序也不带别名）。</para>
        /// </remarks>
        public static JoinQueryOptions? FromQueryable<T>(ISugarQueryable<T> query, Type? primaryEntity = null)
        {
            var builder = query?.QueryBuilder;
            if (builder is null)
            {
                return null;
            }

            var options = new JoinQueryOptions();

            // 主表：字典先登记它，PrimaryAlias 自然就是它
            var primaryAlias = NormalizeAlias(builder.TableShortName);
            if (primaryEntity is not null && !string.IsNullOrWhiteSpace(primaryAlias))
            {
                options.Add(primaryAlias, primaryEntity);
            }

            // 联表：SqlSugar 建 JOIN 时就把「别名 → 实体」记在 JoinQueryInfos 里了
            var joinInfos = builder.JoinQueryInfos;
            if (joinInfos is not null)
            {
                foreach (var info in joinInfos)
                {
                    var alias = NormalizeAlias(info?.ShortName);
                    if (string.IsNullOrWhiteSpace(alias) || info?.EntityType is null)
                    {
                        continue;
                    }

                    if (!options.Aliases.ContainsKey(alias))
                    {
                        options.Add(alias, info.EntityType);
                    }
                }
            }

            return options.Aliases.Count == 0 ? null : options;
        }

        /// <summary>PG 非自动转小写时别名会被加双引号（GetTranslationColumnName），比较前先去掉</summary>
        private static string NormalizeAlias(string? alias)
            => (alias ?? string.Empty).Trim().Trim('"');
    }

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
        private static TQuery ApplySearchConditions<TQuery, TSearch>(TQuery query, TSearch search, JoinQueryOptions? joinOptions = null)
            where TSearch : BaseSearch
        {
            if (query == null)
            {
                return query;
            }

            if (search.All)
            {
                // 全量查询（不分页的树/下拉）同样要有个稳定顺序，否则每次刷新行的先后都可能变
                return ApplyOrderBy(query, BuildOrderByModels<TQuery>(search, ignoreOrderParams: true, joinOptions));
            }

            ValidateSearchFields<TQuery>(search, joinOptions);

            // 传实体类型：让条件值按列的真实类型转换（数字列不能拿字符串去比较）
            var conditions = search.ToConditionalModels(typeof(TQuery));
            if (conditions.Any())
            {
                dynamic dynQuery = query;
                dynQuery = dynQuery.Where(conditions);
                query = dynQuery;
            }

            return ApplyOrderBy(query, BuildOrderByModels<TQuery>(search, ignoreOrderParams: false, joinOptions));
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
        private static List<OrderByModel> BuildOrderByModels<TQuery>(BaseSearch search, bool ignoreOrderParams, JoinQueryOptions? joinOptions = null)
        {
            var orderByModels = ignoreOrderParams ? new List<OrderByModel>() : search.ToOrderByModels();

            // 不是所有查询对象都有 Id（联表查询 / 视图投影），没有就跳过，不能硬拼一个不存在的列
            if (HasOrderableColumn<TQuery>("Id"))
            {
                orderByModels.Add(new OrderByModel
                {
                    // 联表时必须限定主表别名：三张表都有 Id，裸 "id" 在 PostgreSQL 里报
                    // “42702: column reference "id" is ambiguous”；单表没有别名，保持裸列名。
                    FieldName = BaseSearchExtensions.QualifyColumn(joinOptions?.PrimaryAlias, "Id"),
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
        /// 3) 单表查询不接受表别名（tableAs）——动态查询没有别名，放行只会把 500 伪装成"查不到数据"；
        ///    联表查询（传了 <see cref="JoinQueryOptions"/>）只放行登记过的别名，且列必须是该别名实体的可写列；
        /// 4) 独立排序字段（sortField）同样来自请求体，走同一套校验，否则 ORDER BY 就是注入点。
        /// </summary>
        private static void ValidateSearchFields<TQuery>(BaseSearch search, JoinQueryOptions? joinOptions = null)
        {
            var queryParams = search?.QueryParams;
            var fields = queryParams?.FiledParams;
            if (fields is { Count: > 0 })
            {
                foreach (var field in fields)
                {
                    var filedName = field.FiledName?.Trim();
                    if (string.IsNullOrWhiteSpace(filedName))
                    {
                        continue;
                    }

                    ValidateOneSearchField<TQuery>(filedName!, field.TableAs, joinOptions);
                }
            }

            var sortField = queryParams?.SortField?.Trim();
            if (!string.IsNullOrWhiteSpace(sortField))
            {
                ValidateOneSearchField<TQuery>(sortField!, queryParams!.SortTableAs, joinOptions);
            }
        }

        /// <summary>
        /// 校验单个来源字段（条件或排序）
        /// </summary>
        private static void ValidateOneSearchField<TQuery>(string filedName, string? tableAs, JoinQueryOptions? joinOptions)
        {
            if (ForbiddenSearchFields.Contains(filedName))
            {
                throw Oops.Err(400, $"不支持按字段 {filedName} 查询");
            }

            if (joinOptions is null)
            {
                // 单表动态查询：没有别名概念，带别名一律拒绝（沿用原有提示，避免把 500 当成"查询没结果"）
                if (!string.IsNullOrWhiteSpace(tableAs))
                {
                    throw Oops.Err(400, $"查询不支持表别名条件：{tableAs}.{filedName}");
                }

                var singleTypes = typeof(TQuery).IsGenericType
                    ? typeof(TQuery).GetGenericArguments()
                    : Type.EmptyTypes;

                if (!singleTypes.Any(t => HasWritableColumn(t, filedName)))
                {
                    throw Oops.Err(400, $"不支持的查询字段：{filedName}");
                }

                return;
            }

            // 联表动态查询：别名必须是登记过的表，列必须是该表的可写列
            if (!string.IsNullOrWhiteSpace(tableAs))
            {
                if (!joinOptions.Aliases.TryGetValue(tableAs.Trim(), out var aliasedType))
                {
                    // 带上本接口声明的别名清单：列设置里手填的「t.Name」写错一个字母时，用户要能自己看出来
                    throw Oops.Err(400, $"未声明的表别名：{tableAs}（本接口声明：{string.Join("/", joinOptions.Aliases.Keys)}）");
                }

                if (!HasWritableColumn(aliasedType, filedName))
                {
                    throw Oops.Err(400, $"不支持的查询字段：{tableAs}.{filedName}（表 {tableAs} 里没有这个可写列）");
                }

                return;
            }

            // 没带别名：列在多张表里重名时必须显式指明，否则生成的裸列名会被数据库判为歧义（42702）
            var owners = joinOptions.Aliases
                .Where(a => HasWritableColumn(a.Value, filedName))
                .Select(a => a.Key)
                .ToList();

            if (owners.Count == 0)
            {
                throw Oops.Err(400, $"不支持的查询字段：{filedName}（本接口声明的表：{string.Join("/", joinOptions.Aliases.Keys)}）");
            }

            if (owners.Count > 1)
            {
                throw Oops.Err(400, $"字段 {filedName} 在联表查询里属于多张表（{string.Join("/", owners)}），请用 tableAs 指明表别名");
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
            // 联表重载一律自动读别名：SqlSugar 建 JOIN 时已经把「别名 → 实体」写进 QueryBuilder，
            // 业务代码不用再手写 JoinQueryOptions.Create(("u", typeof(...)), ...) 维护第二份别名表
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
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
            return ApplySearchConditions(query, search, JoinQueryOptions.FromQueryable(query, typeof(T)));
        }

        #endregion

        /// <summary>
        /// 联表动态条件（两表）：filedParams 可以用 tableAs 指定已声明的表别名，
        /// 兜底排序（主键倒序）也用主表别名限定。
        /// </summary>
        public static ISugarQueryable<T, T2> Where<T, T2, TSearch>(
            this ISugarQueryable<T, T2> query,
            TSearch search,
            JoinQueryOptions joinOptions)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search, joinOptions);
        }

        /// <summary>
        /// 联表动态条件（三表）：filedParams 可以用 tableAs 指定已声明的表别名，
        /// 兜底排序（主键倒序）也用主表别名限定。
        /// </summary>
        public static ISugarQueryable<T, T2, T3> Where<T, T2, T3, TSearch>(
            this ISugarQueryable<T, T2, T3> query,
            TSearch search,
            JoinQueryOptions joinOptions)
            where TSearch : BaseSearch, new()
        {
            return ApplySearchConditions(query, search, joinOptions);
        }

        #endregion
    }
}
