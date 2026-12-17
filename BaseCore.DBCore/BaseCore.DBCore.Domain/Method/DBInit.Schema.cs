using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model.Base;
using BaseCore.DBCore.Model;
using Furion;
using Furion.DatabaseAccessor;
using LogHelper;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// DBInit 的分部实现：建库标记文件 / 品牌迁移 / 补列与索引 DDL。
    /// </summary>
    public static partial class DBInit
    {
        #region 查看是否已初始化过数据库

        private static string InitDBFile = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "AInitDB.txt");

        public static void WriteDbInitOK()
        {
            try
            {

                File.WriteAllText(InitDBFile, "1");

            }
            catch (Exception)
            {

            }
        }

        public static bool CheckWriteDbInitOK()
        {
            try
            {
                if (File.Exists(InitDBFile))
                {
                    var res = File.ReadAllText(InitDBFile);

                    return res == "1";
                }
                else
                {
                    return false;
                }

            }
            catch (Exception)
            {

            }

            return false;
        }

        #endregion

        /// <summary>
        /// 目标库里是否已经有底座的核心表。
        /// </summary>
        /// <remarks>
        /// 用途：<c>AInitDB.txt</c> 只证明「这个输出目录曾经初始化过某个库」，换库/重建库后它仍然在，
        /// 单看它会让全量建表被跳过。这里用三张最基础的表做哨兵（用户/系统配置/租户），
        /// 缺任意一张就按「没初始化过」处理。探测失败（连不上库等）同样按未初始化处理，
        /// 让后面的全量初始化去给出真正的错误信息，而不是静默跳过。
        /// </remarks>
        private static bool CoreTablesInitialized()
        {
            try
            {
                using var probeDb = ConnInit.GetDbNew();

                return probeDb.DbMaintenance.IsAnyTable("SYS_USER", false)
                       && probeDb.DbMaintenance.IsAnyTable("SYS_CONFIG", false)
                       && probeDb.DbMaintenance.IsAnyTable("SYS_TENANT", false);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 检查核心表是否存在失败，按未初始化处理");
                return false;
            }
        }

        /// <summary>
        /// 品牌配置迁移：把旧版散落在 SYS_PLAT_CONFIG（平台）与 SYS_CONFIG（各租户）里的
        /// ui.title / ui.logo / ui.footer / ui.primaryColor 四行键值，合成 SYS_BRANDING 的一行。
        /// </summary>
        /// <remarks>
        /// 幂等：SYS_BRANDING 里已经有任意一行就直接跳过（迁移只做一次）。
        /// 迁移成功后删除旧键值行，否则系统配置/平台配置页里还能改到它们，但界面根本不读，属于“假配置”。
        /// </remarks>
        private static void MigrateBranding(ISqlSugarClient db)
        {
            if (db.Queryable<SysBranding>().IgnoreAllFilters().Any())
            {
                return;
            }

            var codes = new[] { "ui.title", "ui.logo", "ui.footer", "ui.primaryColor" };

            var platformRows = db.Queryable<PlatConfig>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Where(x => codes.Contains(x.Code!))
                .ToList();

            if (platformRows.Count > 0)
            {
                InsertBrandingRow(db, BrandingScope.Platform, BrandingScope.PlatformTenantCode, platformRows.Select(x => (x.Code, x.Value)));
            }

            var tenantRows = db.Queryable<SysConfig>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Where(x => codes.Contains(x.Code!))
                .ToList();

            foreach (var group in tenantRows.GroupBy(x => x.TenantId ?? string.Empty))
            {
                if (string.IsNullOrWhiteSpace(group.Key))
                {
                    continue;
                }

                InsertBrandingRow(db, BrandingScope.Tenant, group.Key, group.Select(x => (x.Code, x.Value)));
            }

            if (platformRows.Count > 0)
            {
                // Deleteable 不支持 ClearFilter（走 AOP 过滤会带上租户条件），这里直接发参数化 SQL。
                // 标识符引号与参数前缀按方言来：Oracle 只认冒号参数，MySQL 要反引号，SQL Server 要方括号。
                var p = ParamPrefix(db);
                db.Ado.ExecuteCommand(
                    $"DELETE FROM {Quote(db, "plat_config")} WHERE {Quote(db, "code")} IN ({p}c0, {p}c1, {p}c2, {p}c3)",
                    new List<SugarParameter>
                    {
                        new(p + "c0", codes[0]),
                        new(p + "c1", codes[1]),
                        new(p + "c2", codes[2]),
                        new(p + "c3", codes[3])
                    });
            }

            if (tenantRows.Count > 0)
            {
                var p = ParamPrefix(db);
                db.Ado.ExecuteCommand(
                    $"DELETE FROM {Quote(db, "sys_config")} WHERE {Quote(db, "code")} IN ({p}c0, {p}c1, {p}c2, {p}c3)",
                    new List<SugarParameter>
                    {
                        new(p + "c0", codes[0]),
                        new(p + "c1", codes[1]),
                        new(p + "c2", codes[2]),
                        new(p + "c3", codes[3])
                    });
            }
        }

        /// <summary>标识符引号：MySQL 反引号、SQL Server 方括号、其余（PostgreSQL / Oracle / SQLite）双引号</summary>
        private static string Quote(ISqlSugarClient db, string name) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.MySql or DbType.MySqlConnector => $"`{name}`",
            DbType.SqlServer => $"[{name}]",
            _ => $"\"{name}\""
        };

        /// <summary>参数前缀：Oracle 用冒号，其余数据库用 @（写死 @ 在 Oracle 上会报“无效字符”）</summary>
        private static string ParamPrefix(ISqlSugarClient db)
            => db.CurrentConnectionConfig.DbType == DbType.Oracle ? ":" : "@";

        /// <summary>
        /// 把一组 ui.* 键值写成一行品牌配置
        /// </summary>
        private static void InsertBrandingRow(ISqlSugarClient db, int scope, string tenantCode, IEnumerable<(string? Code, string? Value)> rows)
        {
            var values = rows
                .Where(x => !string.IsNullOrWhiteSpace(x.Code))
                .GroupBy(x => x.Code!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

            string? Pick(string code) => values.TryGetValue(code, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

            var title = Pick("ui.title");
            if (string.IsNullOrWhiteSpace(title) && scope == BrandingScope.Tenant)
            {
                // 租户没配名称就等于“沿用平台”，没必要占一行
                return;
            }

            db.Insertable(new SysBranding
            {
                Id = YitIdHelper.NextId(),
                Scope = scope,
                TenantId = tenantCode,
                OrgId = 1,
                Title = (title ?? "BaseCore 管理后台").Trim(),
                Logo = Pick("ui.logo") ?? string.Empty,
                Footer = Pick("ui.footer") ?? string.Empty,
                PrimaryColor = Pick("ui.primaryColor") ?? "#0d6efd",
                CreatedId = 1,
                CreatedTime = DateTime.Now,
                IsEnabled = true
            }).ExecuteCommand();
        }

        /// <summary>
        /// 品牌配置出厂值（幂等）：平台 / 默认租户 / 模板租户各补一行，只在对应作用域还没有行时插入。
        /// </summary>
        /// <remarks>
        /// <para>为什么需要：新库没有历史上的 <c>PLAT_CONFIG</c> / <c>SYS_CONFIG</c> 的 <c>ui.*</c> 键值行，
        /// <see cref="MigrateBranding"/> 无事可迁，<c>SYS_BRANDING</c> 就是空表 —— 平台配置页打开一片空白，
        /// 界面只能落到代码里的兜底值（改品牌也无处可存）。</para>
        /// <para>幂等口径：按作用域（平台 / 租户编码）判重，已有行一律不动 —— 用户改过的品牌不能被启动覆盖。
        /// 模板租户也补一行，新开租户按模板租户拷贝配置时才带得上品牌。</para>
        /// </remarks>
        private static void EnsureBrandingSeeds(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_BRANDING", false))
            {
                return;
            }

            var existing = db.Queryable<SysBranding>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .ToList();

            bool Has(int scope, string tenantCode) => existing.Any(x => x.Scope == scope
                && string.Equals(x.TenantId ?? string.Empty, tenantCode, StringComparison.OrdinalIgnoreCase));

            var seeded = 0;

            // 平台：平台后台的品牌（界面标题、主色）
            if (!Has(BrandingScope.Platform, BrandingScope.PlatformTenantCode))
            {
                InsertBrandingRow(db, BrandingScope.Platform, BrandingScope.PlatformTenantCode, new (string?, string?)[]
                {
                    ("ui.title", "平台管理"),
                    ("ui.footer", "BaseCore © 2026"),
                    ("ui.primaryColor", "#3980ea")
                });
                seeded++;
            }

            // 默认租户：登录后租户后台的品牌
            var defaultCode = DBConfigHelper.DefaultCode;
            if (!string.IsNullOrWhiteSpace(defaultCode) && !Has(BrandingScope.Tenant, defaultCode))
            {
                InsertBrandingRow(db, BrandingScope.Tenant, defaultCode, new (string?, string?)[]
                {
                    ("ui.title", "租户管理"),
                    ("ui.footer", "BaseCore © 2026"),
                    ("ui.primaryColor", "#0d6efd")
                });
                seeded++;
            }

            // 模板租户：新开租户按模板租户拷贝配置，品牌跟着带过去
            if (!Has(BrandingScope.Tenant, TenantInitService.TemplateTenantCode))
            {
                InsertBrandingRow(db, BrandingScope.Tenant, TenantInitService.TemplateTenantCode, new (string?, string?)[]
                {
                    ("ui.title", "租户管理"),
                    ("ui.footer", "BaseCore © 2026"),
                    ("ui.primaryColor", "#0d6efd")
                });
                seeded++;
            }

            if (seeded > 0)
            {
                LogSaveHelper.LogSysData($"补齐品牌配置出厂值 {seeded} 行", "DBInit");
            }
        }

        /// <summary>
        /// 平台菜单按编码去重（幂等）：同一租户下同 <c>code</c> 出现多行时合并成一行。
        /// </summary>
        /// <remarks>
        /// <para>重复来源（2026-11 实测）：空库首次启动时 <c>DBSeedService.EnsurePlatformOpsMenus</c> 先按编码
        /// 建出「运维管理」分组与它的页签，随后 <c>InitSysData</c> 里的历史硬编码 Id 种子（<c>InitPlatMenu</c>）
        /// 又盲插一份 —— 同一个 code 在 PLATFORM 下就有了两行：导航重复、角色授权弹窗勾一处另一处不生效、
        /// 按钮显隐按错行判断。</para>
        /// <para>保留哪一行：优先「被角色授权引用最多」的行（授权按菜单 Id 关联，留着被引用的那行最省事）；
        /// 相同则页面/分组优于按钮；再相同保留 Id 最小的（历史硬编码行，按钮种子与平台角色种子引用的就是它）。</para>
        /// <para>合并动作：子行 <c>mstid</c> 从多余行改挂到保留行；<c>plat_role_permission</c> 里指向多余行的授权
        /// 改挂保留行（同一角色已有该行就跳过，避免撞唯一键）；多余行与多余授权都**软删**（留痕，可人工恢复）。</para>
        /// </remarks>
        private static void MergeDuplicatePlatformMenus(ISqlSugarClient db)
        {
            var rows = db.Queryable<PlatMenu>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return;
            }

            var duplicateGroups = rows
                .GroupBy(x => (Tenant: (x.TenantId ?? string.Empty).Trim(),
                               Code: (x.Code ?? string.Empty).Trim().ToLowerInvariant()))
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicateGroups.Count == 0)
            {
                return;
            }

            var hasGrantTable = db.DbMaintenance.IsAnyTable("PLAT_ROLE_PERMISSION", false);
            var grants = hasGrantTable
                ? db.Queryable<PlatRolePermission>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted)
                    .ToList()
                : new List<PlatRolePermission>();

            var grantCounts = grants
                .GroupBy(x => x.MenuId)
                .ToDictionary(g => g.Key, g => g.Count());

            var merged = 0;
            foreach (var group in duplicateGroups)
            {
                var ordered = group
                    .OrderByDescending(x => grantCounts.TryGetValue(x.Id, out var count) ? count : 0)
                    .ThenBy(x => x.Type == SysMenuEnum.Button ? 1 : 0)
                    .ThenBy(x => x.Id)
                    .ToList();

                var keep = ordered[0];
                foreach (var extra in ordered.Skip(1))
                {
                    // 子行（页签/按钮）改挂到保留行
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => x.MstId == keep.Id)
                        .Where(x => x.MstId == extra.Id)
                        .ExecuteCommand();

                    // 角色授权改挂到保留行（同一角色已有该行就跳过）
                    if (hasGrantTable)
                    {
                        foreach (var grant in grants.Where(x => x.MenuId == extra.Id))
                        {
                            var already = grants.Any(x => x.MenuId == keep.Id
                                && x.MstId == grant.MstId
                                && string.Equals(x.TenantId ?? string.Empty, grant.TenantId ?? string.Empty,
                                    StringComparison.OrdinalIgnoreCase));
                            if (already)
                            {
                                continue;
                            }

                            db.Insertable(new PlatRolePermission
                            {
                                Id = YitIdHelper.NextId(),
                                MenuId = keep.Id,
                                MstId = grant.MstId,
                                TenantId = grant.TenantId,
                                OrgId = grant.OrgId,
                                CreatedId = grant.CreatedId,
                            }).ExecuteCommand();
                        }

                        db.Updateable<PlatRolePermission>()
                            .SetColumns(x => x.IsDeleted == true)
                            .Where(x => x.MenuId == extra.Id)
                            .ExecuteCommand();
                    }

                    // 多余行软删（保留数据，误合并可人工恢复）
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => x.IsDeleted == true)
                        .Where(x => x.Id == extra.Id)
                        .ExecuteCommand();

                    merged++;
                }
            }

            if (merged > 0)
            {
                LogSaveHelper.LogSysData(
                    $"合并重复平台菜单 {merged} 行（按编码保留被授权引用的那一行，其余软删）", "DBInit");
            }
        }

        /// <summary>
        /// 把 code 唯一索引改成“只约束未删除行”的索引（按数据库方言）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// CodeFirst 建出来的是普通唯一索引，软删除的行同样占着索引值，于是「删掉一条再新增同编码」会直接撞唯一键，
        /// 而界面查重（NotDel）又查不到冲突。这里按索引名逐个检查：已经是「忽略已删除行」的就跳过，否则重建一次（幂等）。
        /// </para>
        /// <para>
        /// 各库能力不同（需求「其他数据库是否支持带 WHERE 条件的索引」的结论）：
        /// <list type="bullet">
        /// <item>PostgreSQL：<c>CREATE UNIQUE INDEX ... WHERE isdeleted = false</c>（部分索引）。</item>
        /// <item>SQL Server：filtered index，<c>CREATE UNIQUE INDEX ... WHERE isdeleted = 0</c>。</item>
        /// <item>SQLite：partial index，语法与 PostgreSQL 基本一致，<c>WHERE isdeleted = 0</c>。</item>
        /// <item>MySQL：**不支持**带 WHERE 的索引；用 MySQL 8.0.13+ 的函数索引等价实现，
        /// 已删除行用主键 id 做区分值、未删除行恒为 0，于是 (code, tenantid) 在未删除行里仍然唯一。</item>
        /// <item>Oracle：同样没有部分索引，用确定性函数索引（CASE WHEN）达到同样效果。</item>
        /// <item>其它库：不做处理（保留 CodeFirst 的普通唯一索引），仅在日志里提示。</item>
        /// </list>
        /// </para>
        /// </remarks>
        private static void EnsureSoftDeleteUniqueIndexes(ISqlSugarClient db)
        {
            // 索引名 -> (表名, 索引键)。键统一用升序+降序两种写法各自拼，避免方言对 DESC 的差异
            var targets = new Dictionary<string, (string Table, string Keys)>
            {
                ["index_sys_config_code"] = ("sys_config", "code, tenantid"),
                ["index_sys_number_rule_code"] = ("sys_number_rule", "code, tenantid"),
                ["index_sys_tenant_code"] = ("sys_tenant", "code, tenantid"),
                ["index_sys_app_code"] = ("sys_app", "code, tenantid"),
                ["index_sys_api_token_code"] = ("sys_api_token", "code, tenantid"),
            };

            var dbType = db.CurrentConnectionConfig.DbType;
            foreach (var target in targets)
            {
                try
                {
                    switch (dbType)
                    {
                        case DbType.PostgreSQL:
                            EnsurePostgresSoftDeleteIndex(db, target.Key, target.Value.Table, target.Value.Keys);
                            break;
                        case DbType.SqlServer:
                            EnsureSqlServerSoftDeleteIndex(db, target.Key, target.Value.Table, target.Value.Keys);
                            break;
                        case DbType.Sqlite:
                            EnsureSqliteSoftDeleteIndex(db, target.Key, target.Value.Table, target.Value.Keys);
                            break;
                        case DbType.MySql or DbType.MySqlConnector:
                            EnsureMysqlSoftDeleteIndex(db, target.Key, target.Value.Table, target.Value.Keys);
                            break;
                        case DbType.Oracle:
                            EnsureOracleSoftDeleteIndex(db, target.Key, target.Value.Table, target.Value.Keys);
                            break;
                        default:
                            LogSaveHelper.LogSysData(
                                $"[跳过] {dbType} 不支持「忽略已删除行」的唯一索引，{target.Key} 保持 CodeFirst 的普通唯一索引",
                                "DBInit");
                            return;
                    }
                }
                catch (Exception ex)
                {
                    // 软删唯一索引自愈失败不能挡住启动：老库可能没有这张表，或账号没有 DDL 权限
                    LogSaveHelper.LogSaveError(ex, $"[降级] 重建软删唯一索引 {target.Key} 失败（{dbType}）");
                }
            }
        }

        /// <summary>PostgreSQL：查 pg_indexes.indexdef 里有没有 isdeleted 条件，没有就重建部分索引。</summary>
        private static void EnsurePostgresSoftDeleteIndex(ISqlSugarClient db, string indexName, string table, string keys)
        {
            var existing = db.Ado.SqlQuerySingle<string>(
                "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND indexname = @name",
                new { name = indexName });

            if (existing is not null && existing.Contains("isdeleted", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            db.Ado.ExecuteCommand($"DROP INDEX IF EXISTS {indexName}");
            db.Ado.ExecuteCommand(
                $"CREATE UNIQUE INDEX {indexName} ON public.{table} USING btree ({keys.Replace(", ", " DESC, ")} DESC) WHERE isdeleted = false");
        }

        /// <summary>SQL Server：filtered index（带 WHERE 的唯一索引），2016+ 支持 DROP INDEX IF EXISTS。</summary>
        private static void EnsureSqlServerSoftDeleteIndex(ISqlSugarClient db, string indexName, string table, string keys)
        {
            var filter = db.Ado.SqlQuerySingle<string>(
                "SELECT filter_definition FROM sys.indexes WHERE name = @name",
                new { name = indexName });

            if (filter is not null && filter.Contains("isdeleted", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            db.Ado.ExecuteCommand($"DROP INDEX IF EXISTS [{indexName}] ON [{table}]");
            db.Ado.ExecuteCommand(
                $"CREATE UNIQUE INDEX [{indexName}] ON [{table}] ({keys}) WHERE isdeleted = 0");
        }

        /// <summary>SQLite：partial index（CREATE UNIQUE INDEX ... WHERE，SQLite 3.8+）。</summary>
        private static void EnsureSqliteSoftDeleteIndex(ISqlSugarClient db, string indexName, string table, string keys)
        {
            var existing = db.Ado.SqlQuerySingle<string>(
                "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = @name",
                new { name = indexName });

            if (existing is not null && existing.Contains("isdeleted", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            db.Ado.ExecuteCommand($"DROP INDEX IF EXISTS {indexName}");
            db.Ado.ExecuteCommand(
                $"CREATE UNIQUE INDEX {indexName} ON {table} ({keys}) WHERE isdeleted = 0");
        }

        /// <summary>
        /// MySQL：没有部分索引，用函数索引（8.0.13+）等价：已删除行取 id（互不相同），未删除行恒 0，
        /// 于是 (code, tenantid) 在未删除行里唯一。先建新索引 <c>{name}_active</c>，成功后再删旧的普通唯一索引；
        /// 建不出来（5.7/权限不足）就保留旧索引并记一条日志，不删旧索引以免连唯一约束都没了。
        /// </summary>
        private static void EnsureMysqlSoftDeleteIndex(ISqlSugarClient db, string indexName, string table, string keys)
        {
            var activeIndex = indexName + "_active";
            var exists = db.Ado.GetInt(
                "SELECT COUNT(1) FROM information_schema.statistics WHERE table_schema = DATABASE() AND index_name = @name",
                new { name = activeIndex }) > 0;

            if (!exists)
            {
                db.Ado.ExecuteCommand(
                    $"CREATE UNIQUE INDEX `{activeIndex}` ON `{table}` ({keys}, (CASE WHEN isdeleted = 1 THEN id ELSE 0 END))");
            }

            var legacy = db.Ado.GetInt(
                "SELECT COUNT(1) FROM information_schema.statistics WHERE table_schema = DATABASE() AND index_name = @name",
                new { name = indexName }) > 0;
            if (legacy)
            {
                db.Ado.ExecuteCommand($"DROP INDEX `{indexName}` ON `{table}`");
            }
        }

        /// <summary>Oracle：没有部分索引，用确定性函数索引（CASE WHEN）等价实现。</summary>
        private static void EnsureOracleSoftDeleteIndex(ISqlSugarClient db, string indexName, string table, string keys)
        {
            var activeIndex = indexName + "_active";
            var exists = db.Ado.GetInt(
                "SELECT COUNT(1) FROM user_indexes WHERE index_name = :name",
                new { name = activeIndex.ToUpperInvariant() }) > 0;

            if (!exists)
            {
                db.Ado.ExecuteCommand(
                    $"CREATE UNIQUE INDEX {activeIndex} ON {table} ({keys}, CASE WHEN isdeleted = 1 THEN id ELSE 0 END)");
            }

            var legacy = db.Ado.GetInt(
                "SELECT COUNT(1) FROM user_indexes WHERE index_name = :name",
                new { name = indexName.ToUpperInvariant() }) > 0;
            if (legacy)
            {
                db.Ado.ExecuteCommand($"DROP INDEX {indexName}");
            }
        }

        /// <summary>
        /// 非 PostgreSQL 的补列兜底：PostgreSQL 用下面的手写 DDL（带 IF NOT EXISTS / 默认值回填），
        /// 其它库交给 SqlSugar <see cref="IDbMaintenance"/> 生成方言 DDL；失败只记日志，不影响启动。
        /// </summary>
        private static bool EnsureColumnForOtherDb(
            ISqlSugarClient db, string table, string column, string dataType, int length, bool isNullable, object? defaultValue = null)
        {
            try
            {
                if (!db.DbMaintenance.IsAnyTable(table, false))
                {
                    return false;
                }

                if (db.DbMaintenance.GetColumnInfosByTableName(table, false)
                    .Any(x => string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }

                db.DbMaintenance.AddColumn(table, new DbColumnInfo
                {
                    DbColumnName = column,
                    DataType = dataType,
                    Length = length,
                    IsNullable = isNullable,
                    DefaultValue = defaultValue?.ToString()
                });
                return true;
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] {table}.{column} 补列失败（{db.CurrentConnectionConfig.DbType}）");
                return false;
            }
        }

        /// <summary>布尔列的方言类型名（DbMaintenance 需要具体类型，不能直接写 C# 的 bool）。</summary>
        private static string BoolDataType(ISqlSugarClient db) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.SqlServer => "bit",
            DbType.Oracle => "number",
            DbType.Sqlite => "integer",
            _ => "tinyint",
        };

        /// <summary>整数列的方言类型名。</summary>
        private static string IntDataType(ISqlSugarClient db) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.Oracle => "number",
            DbType.Sqlite => "integer",
            _ => "int",
        };

        /// <summary>日期时间列的方言类型名。</summary>
        private static string DateTimeDataType(ISqlSugarClient db) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.SqlServer => "datetime2",
            DbType.Oracle => "timestamp",
            _ => "datetime",
        };

        /// <summary>数字（decimal）列的方言类型名。</summary>
        private static string DecimalDataType(ISqlSugarClient db) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.Oracle => "number",
            DbType.Sqlite => "numeric",
            _ => "decimal(38, 10)",
        };

        /// <summary>大文本列的方言类型名（SQL Server 用 nvarchar(max)，Oracle 用 clob）。</summary>
        private static string TextDataType(ISqlSugarClient db) => db.CurrentConnectionConfig.DbType switch
        {
            DbType.SqlServer => "nvarchar(max)",
            DbType.Oracle => "clob",
            _ => "text",
        };

        /// <summary>
        /// 把非 PostgreSQL 库里的 NOT NULL 列放宽成可空（PostgreSQL 分支用 ALTER ... DROP NOT NULL）。
        /// MySQL/SQL Server 需要先取到原类型再 MODIFY/ALTER COLUMN；Oracle 用 MODIFY (col NULL)；
        /// SQLite 只能重建表，这里不冒险，记日志后跳过。失败只记录，不影响启动。
        /// </summary>
        private static void RelaxColumnNullability(ISqlSugarClient db, string table, string column)
        {
            try
            {
                if (!db.DbMaintenance.IsAnyTable(table, false))
                {
                    return;
                }

                var info = db.DbMaintenance.GetColumnInfosByTableName(table, false)
                    .FirstOrDefault(x => string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase));
                if (info is null || info.IsNullable)
                {
                    return;
                }

                var dbType = db.CurrentConnectionConfig.DbType;
                var tableName = Quote(db, table);
                var columnName = Quote(db, column);
                switch (dbType)
                {
                    case DbType.MySql or DbType.MySqlConnector:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} MODIFY {columnName} {ColumnTypeOf(info)} NULL");
                        break;
                    case DbType.SqlServer:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} ALTER COLUMN {columnName} {ColumnTypeOf(info)} NULL");
                        break;
                    case DbType.Oracle:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} MODIFY ({columnName} NULL)");
                        break;
                    case DbType.Sqlite:
                        LogSaveHelper.LogSysData($"[跳过] SQLite 不支持直接放宽 {table}.{column} 的 NOT NULL 约束", "DBInit");
                        break;
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 放宽 {table}.{column} 可空失败（{db.CurrentConnectionConfig.DbType}）");
            }
        }

        /// <summary>用 DbMaintenance 读回来的列元数据拼方言类型（长度在类型里已经带括号时不重复拼）。</summary>
        private static string ColumnTypeOf(DbColumnInfo info)
        {
            var type = info.DataType;
            return info.Length > 0 && type.IndexOf('(') < 0 ? $"{type}({info.Length})" : type;
        }


        /// <summary>
        /// 给存量表补一个 NOT NULL 布尔列（带默认值，幂等）。
        /// CodeFirst 补列时不给默认值，存量行会因 NULL 违反 NOT NULL（23502），所以这里手工补。
        /// </summary>
        private static void EnsureBooleanColumn(ISqlSugarClient db, string table, string column)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, BoolDataType(db), 0, false, false);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" boolean NOT NULL DEFAULT false");
        }

        /// <summary>
        /// 给存量表补一个 NOT NULL 布尔列（可指定默认值，幂等），并告诉调用方“这一列是不是刚补出来的”。
        /// </summary>
        /// <remarks>
        /// 返回 true 只在本次调用真正建列时为真：调用方可以借此做一次性数据回填
        /// （导入配置的敏感列默认不导出），之后用户手工改过的值不会被每次启动覆盖。
        /// </remarks>
        private static bool EnsureBooleanColumn(ISqlSugarClient db, string table, string column, bool defaultValue)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return EnsureColumnForOtherDb(db, table, column, BoolDataType(db), 0, false, defaultValue ? 1 : 0);
            }

            var exists = db.Ado.SqlQuerySingle<string>(
                "SELECT column_name FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @table AND column_name = @column",
                new { table, column }) is not null;

            if (!exists)
            {
                db.Ado.ExecuteCommand(
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" boolean NOT NULL DEFAULT {(defaultValue ? "true" : "false")}");
            }

            return !exists;
        }

        /// <summary>给存量表补一个可空布尔列（幂等）</summary>
        private static void EnsureNullableBooleanColumn(ISqlSugarClient db, string table, string column)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, BoolDataType(db), 0, true);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" boolean NULL");
        }

        /// <summary>
        /// 删掉存量表上的一列（幂等，仅 PostgreSQL）。
        /// </summary>
        /// <remarks>
        /// CodeFirst 只会补列、不会删列（<c>ExistLogic</c> 只做 ADD COLUMN），
        /// 所以实体里删掉的字段必须在升级里显式 DROP，否则老库会一直留着它白占空间。
        /// 第一个用例是在线用户表废弃的 <c>connectionid</c>。
        /// </remarks>
        private static void DropColumnIfExists(ISqlSugarClient db, string table, string column)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                try
                {
                    if (db.DbMaintenance.IsAnyTable(table, false)
                        && db.DbMaintenance.GetColumnInfosByTableName(table, false)
                            .Any(x => string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase)))
                    {
                        db.DbMaintenance.DropColumn(table, column);
                    }
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, $"[降级] {table}.{column} 删列失败（{db.CurrentConnectionConfig.DbType}）");
                }
                return;
            }

            db.Ado.ExecuteCommand($"ALTER TABLE \"{table}\" DROP COLUMN IF EXISTS \"{column}\"");
        }

        /// <summary>
        /// 给存量表补一个 NOT NULL 整数列（带默认值，幂等）。
        /// </summary>
        /// <remarks>
        /// 和 <see cref="EnsureBooleanColumn(ISqlSugarClient, string, string)"/> 同理：CodeFirst 补列不带默认值，存量行会因 NULL 触发 23502。
        /// 用于角色「数据范围」（<c>sys_role.datascope</c>，默认 1=全部数据，升级后行为不变）。
        /// </remarks>
        private static void EnsureIntColumn(ISqlSugarClient db, string table, string column, int defaultValue)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, IntDataType(db), 0, false, defaultValue);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" integer NOT NULL DEFAULT {defaultValue}");
        }

        /// <summary>
        /// 补一个 NOT NULL 整数列，并把「已经存在但可为空」的历史列一并收敛（幂等）。
        /// </summary>
        /// <remarks>
        /// <see cref="EnsureIntColumn"/> 只处理「列不存在」的情况：如果列被早期手工脚本/CodeFirst 建成了
        /// <c>integer NULL DEFAULT NULL</c>，`ADD COLUMN IF NOT EXISTS` 直接跳过，存量行留 NULL，
        /// 实体上是不可空 <c>int</c>，读取全按 0 处理、再写入时又拿不到默认值。这里补三件事：
        /// 回填 NULL → 默认值、补上 DEFAULT、最后收紧成 NOT NULL。
        /// 用于打印模板「模板类型」（<c>sys_print_template.templatetype</c>，默认 0 = 网页打印）。
        /// </remarks>
        private static void EnsureIntColumnBackfilled(ISqlSugarClient db, string table, string column, int defaultValue)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, IntDataType(db), 0, false, defaultValue);
                try
                {
                    // 方言的标识符引号/参数前缀统一走 Quote()，不要在这里写死双引号
                    db.Ado.ExecuteCommand(
                        $"UPDATE {Quote(db, table)} SET {Quote(db, column)} = {defaultValue} WHERE {Quote(db, column)} IS NULL");
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, $"[降级] 回填 {table}.{column} 默认值失败（{db.CurrentConnectionConfig.DbType}）");
                }
                return;
            }

            EnsureIntColumn(db, table, column, defaultValue);
            db.Ado.ExecuteCommand($"UPDATE \"{table}\" SET \"{column}\" = {defaultValue} WHERE \"{column}\" IS NULL");
            db.Ado.ExecuteCommand($"ALTER TABLE \"{table}\" ALTER COLUMN \"{column}\" SET DEFAULT {defaultValue}");
            db.Ado.ExecuteCommand($"ALTER TABLE \"{table}\" ALTER COLUMN \"{column}\" SET NOT NULL");
        }

        /// <summary>
        /// 把指定表的若干文本列改成允许为空（幂等）。CodeFirst 建表时会把 string? 建成 NOT NULL，
        /// 实测会让「失败原因 / 目标主键」等可空列在写入时报 23502。
        /// </summary>
        private static void EnsureNullableTextColumns(ISqlSugarClient db, string table, IEnumerable<string> columns)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                foreach (var column in columns)
                {
                    RelaxColumnNullability(db, table, column);
                }
                return;
            }

            foreach (var column in columns)
            {
                db.Ado.ExecuteCommand($"ALTER TABLE \"{table}\" ALTER COLUMN \"{column}\" DROP NOT NULL");
            }
        }

        /// <summary>
        /// 给存量表补一组可空的时间列（幂等）。
        /// </summary>
        /// <remarks>
        /// 与 <see cref="EnsureNullableTextColumns(ISqlSugarClient, string, IEnumerable{string})"/> 同理，只是换成时间类型：
        /// <c>InitDB=false</c> 的部署不会走 CodeFirst.InitTables，实体后加的列得靠这里显式补，
        /// 否则运行期 SELECT 会报 <c>42703: column ... does not exist</c>。
        /// 用于定时任务的「执行开始时间 / 手动触发时间」（<c>sys_job.runningsince</c>、<c>sys_job.runnowtime</c>）。
        /// </remarks>
        private static void EnsureNullableDateTimeColumns(ISqlSugarClient db, string table, IEnumerable<string> columns)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                foreach (var column in columns)
                {
                    EnsureColumnForOtherDb(db, table, column, DateTimeDataType(db), 0, true);
                }
                return;
            }

            foreach (var column in columns)
            {
                db.Ado.ExecuteCommand(
                    $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" timestamp without time zone NULL");
            }
        }

        /// <summary>
        /// 给存量表补一个可空字符串列（幂等）。
        /// </summary>
        /// <remarks>
        /// 同 <see cref="EnsureNullableDateTimeColumns(ISqlSugarClient, string, IEnumerable{string})"/>：
        /// <c>InitDB=false</c> 的部署不会走 CodeFirst.InitTables，实体后加的列必须显式补。
        /// 用于定时任务的「服务地址」（<c>sys_job.baseurl</c>）。
        /// </remarks>
        private static void EnsureNullableVarcharColumn(ISqlSugarClient db, string table, string column, int length)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, "varchar", length, true);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" varchar({length}) NULL");
        }

        /// <summary>
        /// 给存量表补一个可空的数字（decimal）列（幂等）。
        /// </summary>
        /// <remarks>
        /// 同 <see cref="EnsureNullableVarcharColumn(ISqlSugarClient, string, string, int)"/>：
        /// <c>InitDB=false</c> 的部署不会走 CodeFirst.InitTables，实体后加的列必须显式补，
        /// 否则运行期 SELECT 会报 <c>42703: column ... does not exist</c>。
        /// 用于接口令牌的「运行账号」（<c>sys_api_token.userid</c>）。
        /// PostgreSQL 用不带精度的 <c>numeric</c>，与本库 <c>createdid/updatedid</c> 的实际类型一致
        /// （CodeFirst 把 <c>decimal</c> 建成 <c>numeric</c>）。
        /// </remarks>
        private static void EnsureNullableDecimalColumn(ISqlSugarClient db, string table, string column)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, DecimalDataType(db), 0, true);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" numeric NULL");
        }

        /// <summary>
        /// 把存量字符串列加宽到指定长度（幂等；宽度已经够就什么都不做）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// CodeFirst.InitTables 只会 ADD COLUMN，<b>不会修改已有列的类型</b>：实体把 Length 从 20 调到 50，
        /// 老库（尤其 <c>InitDB=false</c> 的部署）上的 <c>sys_menu.code</c> / <c>plat_menu.code</c> 仍然停在
        /// <c>varchar(20)</c>，插入更长的菜单编码照样抛 `22001: value too long`。所以这里显式 ALTER 一次。
        /// </para>
        /// <para>
        /// 只加宽不收窄：有人手工把列调得更宽时不要在启动时又缩回去（会截断历史数据）。
        /// SQLite 改列类型要重建表，这里记日志跳过。
        /// </para>
        /// </remarks>
        private static void EnsureVarcharColumnLength(ISqlSugarClient db, string table, string column, int length)
        {
            try
            {
                if (!db.DbMaintenance.IsAnyTable(table, false))
                {
                    return;
                }

                var info = db.DbMaintenance.GetColumnInfosByTableName(table, false)
                    .FirstOrDefault(x => string.Equals(x.DbColumnName, column, StringComparison.OrdinalIgnoreCase));
                if (info is null || info.DataType.IndexOf("text", StringComparison.OrdinalIgnoreCase) >= 0 || (info.Length > 0 && info.Length >= length))
                {
                    return;
                }

                var dbType = db.CurrentConnectionConfig.DbType;
                var tableName = Quote(db, table);
                var columnName = Quote(db, column);
                var nullability = info.IsNullable ? "NULL" : "NOT NULL";
                switch (dbType)
                {
                    case DbType.PostgreSQL:
                        // 可空性、默认值、索引都不受影响，只换类型
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} ALTER COLUMN {columnName} TYPE varchar({length})");
                        break;
                    case DbType.MySql or DbType.MySqlConnector:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} MODIFY {columnName} varchar({length}) {nullability}");
                        break;
                    case DbType.SqlServer:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} ALTER COLUMN {columnName} varchar({length}) {nullability}");
                        break;
                    case DbType.Oracle:
                        db.Ado.ExecuteCommand($"ALTER TABLE {tableName} MODIFY ({columnName} varchar2({length}))");
                        break;
                    case DbType.Sqlite:
                        LogSaveHelper.LogSysData($"[跳过] SQLite 不能直接加宽 {table}.{column}（需重建表）", "DBInit");
                        return;
                    default:
                        return;
                }

                LogSaveHelper.LogSysData($"[结构] {table}.{column} 已加宽到 varchar({length})", "DBInit");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 加宽 {table}.{column} 到 varchar({length}) 失败（{db.CurrentConnectionConfig.DbType}）");
            }
        }

        /// <summary>
        /// 查询类按钮固定不记录操作日志的回填标记（平台作用域一行）。
        /// </summary>
        /// <remarks>
        /// 值 <c>1</c> 是旧口径（只处理 <c>:list</c>）；<c>2</c> 是现行口径（<see cref="MenuLogRules"/> 里的全部查询动作）。
        /// 见到旧值会按新口径再回填一次，然后升到 <c>2</c>。
        /// <c>sys_config.code</c> 是 <c>varchar(20)</c>，这个编码必须留在 20 个字符以内。
        /// </remarks>
        private const string BackfillQueryButtonLogMarker = "sys.menuLogBf";

        /// <summary>
        /// 查询类按钮不记录操作日志（一次性回填存量库）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 查询动作本来就不在 <c>OperationLogFilter</c> 的动作白名单里，开关留着「开」只会让人以为它在记日志
        /// （那是死按钮）。所以查询类按钮一律不出厂「开」；确实需要的写操作按钮仍然可以在菜单管理里自己拨。
        /// </para>
        /// <para>
        /// <b>只跑一次</b>：跑完在平台作用域写一行 <see cref="BackfillQueryButtonLogMarker"/>，之后启动不再碰任何
        /// 按钮开关，用户自己改过的值不会被改回去。不能用「<c>UpdatedTime</c> 为空」判重——菜单迁移本身会刷新这一列，
        /// 实测那样会漏掉 6 个查询按钮。
        /// </para>
        /// <para>
        /// 权限码后缀有十几种，SQL 侧写不出这么长的 OR 条件，这里把按钮全量读出来在内存里按
        /// <see cref="MenuLogRules.IsQueryPermission"/> 判定，再按 Id 批量更新。
        /// </para>
        /// </remarks>
        private static void BackfillQueryButtonLogSwitch(ISqlSugarClient db)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return;
            }

            try
            {
                var marker = db.Queryable<SysConfig>()
                    .IgnoreAllFilters()
                    .Where(x => x.TenantId == RuntimeSettingHelper.PlatformScope && x.Code == BackfillQueryButtonLogMarker)
                    .ToList()
                    .FirstOrDefault();

                const string currentVersion = "2";
                if (marker is { IsDeleted: false } && marker.Value == currentVersion)
                {
                    return;
                }

                var sysIds = db.Queryable<SysMenu>()
                  .IgnoreAllFilters()
                  .Where(x => x.Type == SysMenuEnum.Button && x.IsLogOperation)
                  .Where(x => x.PermissionCode != null)
                  .ToList()
                  .Where(x => MenuLogRules.IsQueryPermission(x.PermissionCode))
                  .Select(x => x.Id)
                  .ToList();

                var platIds = db.Queryable<PlatMenu>()
                  .IgnoreAllFilters()
                  .Where(x => x.Type == SysMenuEnum.Button && x.IsLogOperation)
                  .Where(x => x.PermissionCode != null)
                  .ToList()
                  .Where(x => MenuLogRules.IsQueryPermission(x.PermissionCode))
                  .Select(x => x.Id)
                  .ToList();

                var sysRows = sysIds.Count == 0
                    ? 0
                    : db.Updateable<SysMenu>()
                        .SetColumns(x => x.IsLogOperation == false)
                        .Where(x => sysIds.Contains(x.Id))
                        .ExecuteCommand();

                var platRows = platIds.Count == 0
                    ? 0
                    : db.Updateable<PlatMenu>()
                        .SetColumns(x => x.IsLogOperation == false)
                        .Where(x => platIds.Contains(x.Id))
                        .ExecuteCommand();

                if (marker is null)
                {
                    db.Insertable(new SysConfig
                    {
                        Id = YitIdHelper.NextId(),
                        TenantId = RuntimeSettingHelper.PlatformScope,
                        Code = BackfillQueryButtonLogMarker,
                        Name = "查询类按钮操作日志回填标记",
                        Value = currentVersion,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1
                    }).ExecuteCommand();
                }
                else
                {
                    db.Updateable<SysConfig>()
                        .SetColumns(x => x.IsDeleted == false)
                        .SetColumns(x => x.Value == currentVersion)
                        .Where(x => x.Id == marker.Id)
                        .ExecuteCommand();
                }

                LogSaveHelper.LogSysData(
                    $"查询类按钮关闭「记录操作日志」：sys_menu {sysRows} 行、plat_menu {platRows} 行（回填标记 {BackfillQueryButtonLogMarker}={currentVersion} 已写入）",
                    "DBInit");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 查询类按钮关闭「记录操作日志」失败");
            }
        }

        /// <summary>
        /// 「隐藏界面入口的按钮」一次性回填标记（平台作用域一行）。
        /// </summary>
        /// <remarks>
        /// <c>sys_config.code</c> 是 <c>varchar(20)</c>，这个编码必须留在 20 个字符以内。
        /// </remarks>
        private const string BackfillHiddenButtonMarker = "sys.menuHideBf";

        /// <summary>接口令牌「运行账号」一次性回填标记（<c>SYS_CONFIG.Code</c>，平台作用域）</summary>
        private const string BackfillApiTokenRunUserMarker = "sys.apiTkUserBf";

        /// <summary>
        /// 把 <see cref="MenuButtonDefaults.HiddenPermissionCodes"/> 里的按钮一次性改成「不可见」。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 「是否可见」只是界面显示开关：关掉后前端不画入口，角色授权与接口调用照常
        /// （授权树只按「是否启用」过滤，接口拦截由 <c>ButtonVisibilityFilter</c> 判停用）。
        /// 存量库的按钮行都是历史种子建的 <c>IsVisible = true</c>，新口径只对之后新建的行生效，
        /// 所以这里按权限码批量回填一次。
        /// </para>
        /// <para>
        /// <b>只跑一次</b>：跑完写一行 <see cref="BackfillHiddenButtonMarker"/>；之后用户自己在菜单管理里
        /// 把开关拨回去（或别的租户手工关掉），启动不会再改，避免把人的调整覆盖掉。
        /// 必须排在 <c>MigrateMenuPermissionCodes</c> 之后跑：老库的按钮权限码要先归一（<c>sys_op_log:del</c> →
        /// <c>sys_operation_log:del</c>），否则按新权限码匹配不到。
        /// </para>
        /// </remarks>
        private static void BackfillHiddenButtons(ISqlSugarClient db)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return;
            }

            try
            {
                var marker = db.Queryable<SysConfig>()
                    .IgnoreAllFilters()
                    .Where(x => x.TenantId == RuntimeSettingHelper.PlatformScope && x.Code == BackfillHiddenButtonMarker)
                    .ToList()
                    .FirstOrDefault();

                const string currentVersion = "2";
                if (marker is { IsDeleted: false } && marker.Value == currentVersion)
                {
                    return;
                }

                var codes = MenuButtonDefaults.HiddenPermissionCodes.ToList();

                var sysRows = codes.Count == 0
                    ? 0
                    : db.Updateable<SysMenu>()
                        .SetColumns(x => x.IsVisible == false)
                        .Where(x => x.Type == SysMenuEnum.Button && x.IsVisible
                                    && x.PermissionCode != null && codes.Contains(x.PermissionCode!))
                        .ExecuteCommand();

                var platRows = codes.Count == 0
                    ? 0
                    : db.Updateable<PlatMenu>()
                        .SetColumns(x => x.IsVisible == false)
                        .Where(x => x.Type == SysMenuEnum.Button && x.IsVisible
                                    && x.PermissionCode != null && codes.Contains(x.PermissionCode!))
                        .ExecuteCommand();

                if (marker is null)
                {
                    db.Insertable(new SysConfig
                    {
                        Id = YitIdHelper.NextId(),
                        TenantId = RuntimeSettingHelper.PlatformScope,
                        Code = BackfillHiddenButtonMarker,
                        Name = "隐藏按钮回填标记",
                        Value = currentVersion,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1
                    }).ExecuteCommand();
                }
                else
                {
                    db.Updateable<SysConfig>()
                        .SetColumns(x => x.IsDeleted == false)
                        .SetColumns(x => x.Value == currentVersion)
                        .Where(x => x.Id == marker.Id)
                        .ExecuteCommand();
                }

                LogSaveHelper.LogSysData(
                    $"敏感按钮关闭「是否可见」：sys_menu {sysRows} 行、plat_menu {platRows} 行（权限码 {string.Join("/", codes)}；回填标记 {BackfillHiddenButtonMarker}={currentVersion}）",
                    "DBInit");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 回填隐藏按钮失败");
            }
        }

        /// <summary>
        /// 存量接口令牌的「运行账号」一次性回填：<c>USERID = CREATEDID</c>（幂等，跑完写标记）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 升级前令牌调用接口时就是以签发人的身份执行（<c>JwtHandler</c> 用 <c>CreatedId</c> 当 <c>NameIdentifier</c>），
        /// 所以把存量的 <c>userid</c> 补成签发人<b>不改变任何行为</b>，只是让界面能显示「运行账号」，
        /// 而不是一列空白、让人误以为令牌没有身份。
        /// </para>
        /// <para>
        /// 之后管理员可以把运行账号改成专门的服务账号（<c>SysUserTypeEnum.Service</c>），
        /// 业务表的创建人/修改人才会从「某位管理员」变成「某系统」。
        /// </para>
        /// </remarks>
        private static void BackfillApiTokenRunUser(ISqlSugarClient db)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return;
            }

            try
            {
                var marker = db.Queryable<SysConfig>()
                    .IgnoreAllFilters()
                    .Where(x => x.TenantId == RuntimeSettingHelper.PlatformScope && x.Code == BackfillApiTokenRunUserMarker)
                    .ToList()
                    .FirstOrDefault();

                const string currentVersion = "1";
                if (marker is { IsDeleted: false } && marker.Value == currentVersion)
                {
                    return;
                }

                var rows = db.Ado.ExecuteCommand(
                    "UPDATE \"sys_api_token\" SET \"userid\" = \"createdid\" WHERE \"userid\" IS NULL AND \"createdid\" IS NOT NULL");

                if (marker is null)
                {
                    db.Insertable(new SysConfig
                    {
                        Id = YitIdHelper.NextId(),
                        TenantId = RuntimeSettingHelper.PlatformScope,
                        Code = BackfillApiTokenRunUserMarker,
                        Name = "令牌运行账号回填标记",
                        Value = currentVersion,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1
                    }).ExecuteCommand();
                }
                else
                {
                    db.Updateable<SysConfig>()
                        .SetColumns(x => x.IsDeleted == false)
                        .SetColumns(x => x.Value == currentVersion)
                        .Where(x => x.Id == marker.Id)
                        .ExecuteCommand();
                }

                LogSaveHelper.LogSysData(
                    $"接口令牌运行账号回填：sys_api_token {rows} 行（USERID = CREATEDID；回填标记 {BackfillApiTokenRunUserMarker}={currentVersion}）",
                    "DBInit");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 回填令牌运行账号失败");
            }
        }

        /// <summary>
        /// 按钮权限码：老短编码 → 控制器口径（前缀, 新前缀）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 历史上 <c>SYS_MENU.Code</c> / <c>PLAT_MENU.Code</c> 只有 <c>varchar(20)</c>，前缀一长按钮编号就超限，
        /// 于是出现了两套东西：①菜单按钮用短编号（<c>dbconn_list</c>、<c>import_cfg_upd</c>）；
        /// ②权限码本身也退化成别名短码（<c>sys_op_log</c>、<c>plat_api_log</c>…），由 <c>JwtHandler</c> 逐条映射回控制器。
        /// 编号列已加宽到 50，这些别名一律作废：<b>权限码只认「snake(控制器名):动作」，按钮编号 = 权限码把冒号换成下划线</b>。
        /// </para>
        /// <para>
        /// 只改按钮行（<see cref="SysMenuEnum.Button"/>）。页签/目录的 <c>Code</c> 不动——一堆幂等补齐逻辑按页签 Code 定位
        /// （<c>EnsureOpsTab</c>、<c>EnsurePlatformOpsMenus</c> 等），改页签 Code 会再造一份重复页签。
        /// </para>
        /// <para>
        /// 匹配按前缀长度降序，避免 <c>plat_dbconn</c> 被 <c>dbconn</c> 抢先吃掉。
        /// 角色授权在 <c>SYS_ROLE_PERMISSION</c>/<c>PLAT_ROLE_PERMISSION</c> 里按 <c>MenuId</c> 关联，
        /// 改编号与权限码都不影响已有授权。
        /// </para>
        /// </remarks>
        private static readonly (string Old, string New)[] MenuCodeRenames =
        {
            // —— 权限码前缀别名（同时换按钮编号前缀） ——
            ("sys_op_log", "sys_operation_log"),
            ("plat_op_log", "plat_operation_log"),
            ("plat_api_log", "plat_api_access_log"),
            ("sys_print_log", "print_log"),
            ("plat_admin", "plat_user"),
            ("plat_online", "ui_online_user"),
            ("sys_online", "ui_online_user"),
            ("plat_db_connection", "sys_db_connection"),
            ("plat_dbconn", "sys_db_connection"),
            ("dbconn", "sys_db_connection"),
            ("plat_file", "file"),
            ("plat_app", "sys_app"),
            // —— 仅按钮编号是手写短码（权限码本来就是规范码） ——
            ("import_cfg_tpl", "sys_import_config_template"),
            ("import_cfg", "sys_import_config"),
            ("tenant_cfg", "sys_tenant_config"),
            ("num_rule", "sys_number_rule"),
            ("plat_api_token_regen", "plat_api_token_regenerate"),
            ("api_token_regen", "sys_api_token_regenerate"),
            ("print_tpl", "sys_print_template"),
            ("sys_menu_tpl", "sys_menu_template"),
            ("sys_menu_exp", "sys_menu_export"),
            ("sys_menu_imp", "sys_menu_import"),
            ("plat_cfg_captcha", "plat_config_login_captcha"),
            ("plat_cfg_single", "plat_config_single_login"),
        };

        /// <summary>
        /// 把存量菜单的权限码/按钮编号统一成控制器口径（幂等，每次启动跑一遍）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 新建库由种子直接种出规范码，这个方法对它们什么都不做；只有老库需要改名。
        /// 只改名、不插行：行 Id 不变，所以角色授权（按 MenuId 关联）不会丢。
        /// </para>
        /// <para>
        /// 改完后 <c>JwtHandler.CustomActionPermissions</c> 里的别名映射就可以删干净（不再有写死的短码），
        /// 页面 <c>PermissionPrefix</c> 也跟着改成控制器名。
        /// </para>
        /// </remarks>
        private static void MigrateMenuPermissionCodes(ISqlSugarClient db)
        {
            var renames = MenuCodeRenames.OrderByDescending(x => x.Old.Length).ToArray();

            var sysChanged = RenameMenuPermissionCodes(db, "sys_menu", renames);
            var platChanged = RenameMenuPermissionCodes(db, "plat_menu", renames);

            // 改名可能让两条按钮落到同一个权限码上（老库里「短编号」和「规范编号」各插过一条），
            // 合并成一条：授权挂到规范编号那条，另一条软删，避免授权弹窗里出现两个一模一样的勾选项。
            MergeDuplicatePermissionButtons(db);

            if (sysChanged > 0 || platChanged > 0)
            {
                LogSaveHelper.LogSysData(
                    $"菜单权限码统一成控制器口径：sys_menu {sysChanged} 行、plat_menu {platChanged} 行（短码别名已作废）",
                    "DBInit");
            }
        }

        /// <summary>
        /// 单张菜单表按 <see cref="MenuCodeRenames"/> 改名（幂等）。
        /// </summary>
        /// <remarks>
        /// 目标编号在同租户里已被别的行占用时只改权限码、保留旧编号并记日志——
        /// 唯一索引会拦住重名，硬改会把启动期整段种子带停。
        /// </remarks>
        private static int RenameMenuPermissionCodes(ISqlSugarClient db, string table, (string Old, string New)[] renames)
        {
            if (!db.DbMaintenance.IsAnyTable(table, false))
            {
                return 0;
            }

            try
            {
                if (string.Equals(table, "sys_menu", StringComparison.OrdinalIgnoreCase))
                {
                    var rows = db.Queryable<SysMenu>().IgnoreAllFilters().ToList();
                    var used = UsedMenuCodes(rows.Select(x => (x.TenantId, x.Code, x.IsDeleted)));
                    var changed = new List<SysMenu>();
                    var skipped = 0;

                    foreach (var row in rows)
                    {
                        var (code, permission, conflict) = RenameMenuCode(row.Code, row.PermissionCode, row.Type, row.TenantId, used, renames, ref skipped);
                        if (conflict || (string.Equals(code, row.Code, StringComparison.Ordinal) && string.Equals(permission, row.PermissionCode, StringComparison.Ordinal)))
                        {
                            continue;
                        }

                        row.Code = code;
                        row.PermissionCode = permission;
                        changed.Add(row);
                    }

                    if (changed.Count == 0)
                    {
                        return 0;
                    }

                    db.Updateable(changed).UpdateColumns(x => new { x.Code, x.PermissionCode }).ExecuteCommand();
                    LogSkippedCodeConflicts(table, skipped);
                    return changed.Count;
                }
                else
                {
                    var rows = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
                    var used = UsedMenuCodes(rows.Select(x => (x.TenantId, x.Code, x.IsDeleted)));
                    var changed = new List<PlatMenu>();
                    var skipped = 0;

                    foreach (var row in rows)
                    {
                        var (code, permission, conflict) = RenameMenuCode(row.Code, row.PermissionCode, row.Type, row.TenantId, used, renames, ref skipped);
                        if (conflict || (string.Equals(code, row.Code, StringComparison.Ordinal) && string.Equals(permission, row.PermissionCode, StringComparison.Ordinal)))
                        {
                            continue;
                        }

                        row.Code = code;
                        row.PermissionCode = permission;
                        changed.Add(row);
                    }

                    if (changed.Count == 0)
                    {
                        return 0;
                    }

                    db.Updateable(changed).UpdateColumns(x => new { x.Code, x.PermissionCode }).ExecuteCommand();
                    LogSkippedCodeConflicts(table, skipped);
                    return changed.Count;
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 统一 {table} 菜单权限码失败");
                return 0;
            }
        }

        /// <summary>
        /// 合并「同租户 + 同权限码」的重复按钮行（幂等）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 改名会让原本两个不同编号的按钮落到同一个权限码上（老库既有手写短编号 <c>…_tpl</c>，
        /// 又有按新规则种出来的 <c>…_template</c>）。授权弹窗按权限码出勾选项，重复行就是两个一模一样的开关。
        /// </para>
        /// <para>
        /// 保留「编号 = 权限码把冒号换成下划线」的那条（规范编号），把另一条的角色授权（<c>MenuId</c>）接到它上面，
        /// 再把多余那条软删——授权不丢，勾选项只剩一个。
        /// </para>
        /// </remarks>
        private static void MergeDuplicatePermissionButtons(ISqlSugarClient db)
        {
            try
            {
                if (db.DbMaintenance.IsAnyTable("sys_menu", false))
                {
                    var menus = db.Queryable<SysMenu>().IgnoreAllFilters()
                        .Where(x => !x.IsDeleted && x.Type == SysMenuEnum.Button)
                        .Where(x => x.PermissionCode != null && x.PermissionCode != "")
                        .ToList();

                    var losers = new List<SysMenu>();
                    var winners = new Dictionary<decimal, decimal>();

                    foreach (var group in menus.GroupBy(x => ((x.TenantId ?? string.Empty) + "|" + x.PermissionCode).ToLowerInvariant()))
                    {
                        if (group.Count() < 2)
                        {
                            continue;
                        }

                        var canonical = group.First().PermissionCode!.Replace(':', '_');
                        var keep = group.FirstOrDefault(x => string.Equals(x.Code, canonical, StringComparison.OrdinalIgnoreCase))
                                   ?? group.OrderBy(x => x.CreatedTime).First();

                        foreach (var loser in group.Where(x => x.Id != keep.Id))
                        {
                            losers.Add(loser);
                            winners[loser.Id] = keep.Id;
                        }
                    }

                    if (losers.Count > 0)
                    {
                        if (db.DbMaintenance.IsAnyTable("sys_role_permission", false))
                        {
                            foreach (var (loserId, winnerId) in winners)
                            {
                                db.Updateable<SysRolePermission>()
                                    .SetColumns(x => x.MenuId == winnerId)
                                    .Where(x => x.MenuId == loserId)
                                    .ExecuteCommand();
                            }
                        }

                        db.Updateable<SysMenu>()
                            .SetColumns(x => x.IsDeleted == true)
                            .Where(x => losers.Select(y => y.Id).Contains(x.Id))
                            .ExecuteCommand();

                        LogSaveHelper.LogSysData($"合并重复权限按钮：sys_menu 软删 {losers.Count} 行（授权已转到规范编号那行）", "DBInit");
                    }
                }

                if (db.DbMaintenance.IsAnyTable("plat_menu", false))
                {
                    var menus = db.Queryable<PlatMenu>().IgnoreAllFilters()
                        .Where(x => !x.IsDeleted && x.Type == SysMenuEnum.Button)
                        .Where(x => x.PermissionCode != null && x.PermissionCode != "")
                        .ToList();

                    var losers = new List<PlatMenu>();
                    var winners = new Dictionary<decimal, decimal>();

                    foreach (var group in menus.GroupBy(x => ((x.TenantId ?? string.Empty) + "|" + x.PermissionCode).ToLowerInvariant()))
                    {
                        if (group.Count() < 2)
                        {
                            continue;
                        }

                        var canonical = group.First().PermissionCode!.Replace(':', '_');
                        var keep = group.FirstOrDefault(x => string.Equals(x.Code, canonical, StringComparison.OrdinalIgnoreCase))
                                   ?? group.OrderBy(x => x.CreatedTime).First();

                        foreach (var loser in group.Where(x => x.Id != keep.Id))
                        {
                            losers.Add(loser);
                            winners[loser.Id] = keep.Id;
                        }
                    }

                    if (losers.Count > 0)
                    {
                        if (db.DbMaintenance.IsAnyTable("plat_role_permission", false))
                        {
                            foreach (var (loserId, winnerId) in winners)
                            {
                                db.Updateable<PlatRolePermission>()
                                    .SetColumns(x => x.MenuId == winnerId)
                                    .Where(x => x.MenuId == loserId)
                                    .ExecuteCommand();
                            }
                        }

                        db.Updateable<PlatMenu>()
                            .SetColumns(x => x.IsDeleted == true)
                            .Where(x => losers.Select(y => y.Id).Contains(x.Id))
                            .ExecuteCommand();

                        LogSaveHelper.LogSysData($"合并重复权限按钮：plat_menu 软删 {losers.Count} 行（授权已转到规范编号那行）", "DBInit");
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 合并重复权限按钮失败");
            }
        }

        /// <summary>
        /// 已有编号集合（<c>租户|编号</c>），用来挡「改完撞唯一索引」。
        /// </summary>
        private static HashSet<string> UsedMenuCodes(IEnumerable<(string? TenantId, string? Code, bool IsDeleted)> rows)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (tenantId, code, isDeleted) in rows)
            {
                if (!isDeleted)
                {
                    used.Add((tenantId ?? string.Empty) + "|" + (code ?? string.Empty));
                }
            }

            return used;
        }

        /// <summary>
        /// 算一条菜单行的新编号/新权限码；返回的 <c>Conflict</c> 为 true 表示该行整条跳过（编号撞名）。
        /// </summary>
        private static (string? Code, string? PermissionCode, bool Conflict) RenameMenuCode(
            string? oldCode, string? oldPermission, SysMenuEnum type, string? tenantId,
            HashSet<string> usedCodes, (string Old, string New)[] renames, ref int skipped)
        {
            var newCode = oldCode;
            var newPermission = oldPermission;

            // ① 权限码前缀（冒号前）命中别名就换成控制器口径
            if (!string.IsNullOrEmpty(oldPermission))
            {
                var idx = oldPermission!.IndexOf(':');
                var prefix = idx > 0 ? oldPermission[..idx] : oldPermission;
                var suffix = idx > 0 ? oldPermission[idx..] : string.Empty;
                foreach (var (oldPrefix, newPrefix) in renames)
                {
                    if (!string.Equals(oldPrefix, prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.Equals(oldPrefix, newPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        newPermission = newPrefix + suffix;
                    }

                    break;
                }
            }

            // ② 按钮编号跟着该表改名（页签/目录的 Code 不动：一堆补齐逻辑按页签 Code 定位）
            if (type != SysMenuEnum.Button || string.IsNullOrEmpty(oldCode))
            {
                return (newCode, newPermission, false);
            }

            foreach (var (oldPrefix, newPrefix) in renames)
            {
                if (!oldCode!.StartsWith(oldPrefix + "_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = newPrefix + oldCode[oldPrefix.Length..];
                if (string.Equals(candidate, oldCode, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                var tenantKey = tenantId ?? string.Empty;
                if (usedCodes.Contains(tenantKey + "|" + candidate))
                {
                    // 同租户已有这个编号（多半是种子先按规范码插过一行）：只改权限码，编号留旧值，别让唯一索引炸启动
                    skipped++;
                    break;
                }

                usedCodes.Remove(tenantKey + "|" + oldCode);
                usedCodes.Add(tenantKey + "|" + candidate);
                newCode = candidate;
                break;
            }

            return (newCode, newPermission, false);
        }

        private static void LogSkippedCodeConflicts(string table, int skipped)
        {
            if (skipped > 0)
            {
                LogSaveHelper.LogSysData(
                    $"[跳过] {table} 有 {skipped} 个按钮编号目标已被占用（同租户重名），只改权限码不改编号",
                    "DBInit");
            }
        }

        /// <summary>
        /// 给存量表补一个可空的 text 列（幂等）。
        /// </summary>
        /// <remarks>
        /// 与 <see cref="EnsureNullableVarcharColumn(ISqlSugarClient, string, string, int)"/> 同理，只是不限长度。
        /// 用于定时任务执行日志的「传入参数」（<c>sys_job_log.requestparams</c>）：请求体可能很长，
        /// varchar 默认长度会截断，排查问题时反而看不到关键字段。
        /// </remarks>
        private static void EnsureNullableTextColumn(ISqlSugarClient db, string table, string column)
        {            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                EnsureColumnForOtherDb(db, table, column, TextDataType(db), 0, true);
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" text NULL");
        }

        /// <summary>
        /// 消息中心改主子表后的老数据回填（幂等）：
        /// 模板把主表缓存列里的按钮动作拆进子表；旧订阅行按「租户 + 模板」归并成一条主表 + 若干订阅人子表。
        /// </summary>
        /// <remarks>
        /// 老库升级上来时子表是空的。模板侧不改主表缓存列（派发还读它们）；订阅侧把每组里创建时间最早的一行
        /// 就地转成主表（SubscriberId 置 0、渠道取并集），其余行软删成子表行，所以第二次启动不会再命中。
        /// </remarks>
        private static void MigrateMessageCenterMasterDetail()
        {
            using var db = ConnInit.GetDbNew();

            // ① 模板：主表 ActionCode/ActionCodes → SYS_MESSAGE_TEMPLATE_ACTION
            var templates = db.Queryable<SysMessageTemplate>()
                .Where(x => !x.IsDeleted)
                .Select(x => new { x.Id, x.TenantId, x.ActionCode, x.ActionCodes })
                .ToList();
            if (templates.Count > 0)
            {
                var templateIds = templates.Select(x => x.Id).ToList();
                var filled = db.Queryable<SysMessageTemplateAction>()
                    .Where(x => !x.IsDeleted)
                    .Where(x => templateIds.Contains(x.MstId))
                    .Select(x => x.MstId)
                    .ToList()
                    .ToHashSet();

                var actions = new List<SysMessageTemplateAction>();
                foreach (var template in templates)
                {
                    if (filled.Contains(template.Id)) continue;
                    var codes = SplitMessageActionCodes(template.ActionCode, template.ActionCodes);
                    for (var i = 0; i < codes.Count; i++)
                    {
                        actions.Add(new SysMessageTemplateAction
                        {
                            Id = YitIdHelper.NextId(),
                            MstId = template.Id,
                            ActionCode = codes[i],
                            OrderNo = i,
                            TenantId = template.TenantId,
                            OrgId = 0,
                            IsDeleted = false,
                            IsEnabled = true,
                            CreatedId = 1
                        });
                    }
                }

                if (actions.Count > 0)
                {
                    db.Insertable(actions).ExecuteCommand();
                    LogSaveHelper.LogSysData(
                        $"消息模板按钮动作回填子表：{actions.Count} 条（{actions.Select(x => x.MstId).Distinct().Count()} 个模板）",
                        "DBInit");
                }
            }

            // ② 订阅：旧结构「一行一个订阅人」按（租户, 模板）归并成主表 + 订阅人子表
            var legacyRows = db.Queryable<SysMessageSubscription>()
                .Where(x => !x.IsDeleted)
                .Where(x => x.SubscriberId != 0 && x.TemplateId != 0)
                .ToList();
            if (legacyRows.Count == 0) return;

            var convertedMasters = 0;
            var insertedTargets = 0;
            foreach (var group in legacyRows.GroupBy(x => new { x.TenantId, x.TemplateId }))
            {
                var rows = group.OrderBy(x => x.CreatedTime ?? DateTime.MinValue).ThenBy(x => x.Id).ToList();
                var tenantId = group.Key.TenantId;
                var templateId = group.Key.TemplateId;

                var master = db.Queryable<SysMessageSubscription>()
                    .Where(x => !x.IsDeleted && x.TemplateId == templateId && x.SubscriberId == 0)
                    .WhereIF(!string.IsNullOrEmpty(tenantId), x => x.TenantId == tenantId)
                    .WhereIF(string.IsNullOrEmpty(tenantId), x => string.IsNullOrEmpty(x.TenantId))
                    .First();

                var masterId = master?.Id ?? rows[0].Id;
                var mask = rows.Aggregate(0, (current, row) => current | row.ChannelMask);

                if (master is null)
                {
                    var masterRow = rows[0];
                    db.Updateable<SysMessageSubscription>()
                        .SetColumns(x => x.SubscriberType == 0)
                        .SetColumns(x => x.SubscriberId == 0)
                        .SetColumns(x => x.ChannelMask == (mask <= 0 ? MessageChannelMask.InternalOnly : mask))
                        .Where(x => x.Id == masterRow.Id)
                        .ExecuteCommand();
                    convertedMasters++;
                }

                var existing = db.Queryable<SysMessageSubscriptionTarget>()
                    .Where(x => !x.IsDeleted && x.MstId == masterId)
                    .Select(x => new { x.SubscriberType, x.SubscriberId })
                    .ToList()
                    .Select(x => (x.SubscriberType, x.SubscriberId))
                    .ToHashSet();

                var targets = new List<SysMessageSubscriptionTarget>();
                foreach (var row in rows)
                {
                    if (!existing.Add((row.SubscriberType, row.SubscriberId))) continue;
                    targets.Add(new SysMessageSubscriptionTarget
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = masterId,
                        SubscriberType = row.SubscriberType,
                        SubscriberId = row.SubscriberId,
                        TenantId = tenantId,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1
                    });
                }

                if (targets.Count > 0)
                {
                    db.Insertable(targets).ExecuteCommand();
                    insertedTargets += targets.Count;
                }

                var legacyIds = rows.Where(x => x.Id != masterId).Select(x => x.Id).ToList();
                if (legacyIds.Count > 0)
                {
                    db.Updateable<SysMessageSubscription>()
                        .SetColumns(x => x.IsDeleted == true)
                        .Where(x => legacyIds.Contains(x.Id))
                        .ExecuteCommand();
                }
            }

            if (convertedMasters > 0 || insertedTargets > 0)
            {
                LogSaveHelper.LogSysData(
                    $"消息订阅回填主子表：新建主表 {convertedMasters} 条、写入订阅人 {insertedTargets} 条",
                    "DBInit");
            }
        }

        /// <summary>
        /// 拆主表缓存列里的按钮动作：优先按 JSON 数组解析 ActionCodes，失败再按逗号/分号/换行拆；
        /// 与 Messaging 侧的 <c>MessageActionCodes.Split</c> 保持同一口径（DBCore 不引用 Messaging）。
        /// </summary>
        private static List<string> SplitMessageActionCodes(string? actionCode, string? actionCodes)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string? code)
            {
                var value = code?.Trim();
                if (string.IsNullOrEmpty(value)) return;
                if (value.StartsWith("[") || value.EndsWith("]")) return;
                if (seen.Add(value)) result.Add(value);
            }

            Add(actionCode);
            if (!string.IsNullOrWhiteSpace(actionCodes))
            {
                var text = actionCodes.Trim();
                if (text.StartsWith("["))
                {
                    try
                    {
                        using var document = System.Text.Json.JsonDocument.Parse(text);
                        if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var element in document.RootElement.EnumerateArray())
                            {
                                if (element.ValueKind == System.Text.Json.JsonValueKind.String)
                                {
                                    Add(element.GetString());
                                }
                            }
                        }
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        // 不是合法 JSON 就退到分隔符拆分
                        foreach (var part in text.Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            Add(part);
                        }
                    }
                }
                else
                {
                    foreach (var part in text.Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        Add(part);
                    }
                }
            }

            return result;
        }

    }
}