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
        /// 把 code 唯一索引改成“只约束未删除行”的部分唯一索引（PostgreSQL）。
        /// CodeFirst 建出来的是普通唯一索引，软删除的行同样占着索引值，
        /// 于是“删掉一条再新增同编码”会直接撞 23505，而界面查重（NotDel）又查不到冲突。
        /// 这里按索引名逐个检查：已经是带 isdeleted 条件的就跳过，否则重建一次（幂等）。
        /// </summary>
        private static void EnsureSoftDeleteUniqueIndexes(ISqlSugarClient db)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return;
            }

            // 索引名 -> (表名, 索引键)
            var targets = new Dictionary<string, (string Table, string Keys)>
            {
                ["index_sys_config_code"] = ("sys_config", "code DESC, tenantid DESC"),
                ["index_sys_number_rule_code"] = ("sys_number_rule", "code DESC, tenantid DESC"),
                ["index_sys_tenant_code"] = ("sys_tenant", "code DESC, tenantid DESC"),
                ["index_sys_app_code"] = ("sys_app", "code DESC, tenantid DESC"),
                ["index_sys_api_token_code"] = ("sys_api_token", "code DESC, tenantid DESC"),
            };

            foreach (var target in targets)
            {
                var existing = db.Ado.SqlQuerySingle<string>(
                    "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND indexname = @name",
                    new { name = target.Key });

                if (existing is not null && existing.Contains("isdeleted", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                db.Ado.ExecuteCommand($"DROP INDEX IF EXISTS {target.Key}");
                db.Ado.ExecuteCommand(
                    $"CREATE UNIQUE INDEX {target.Key} ON public.{target.Value.Table} USING btree ({target.Value.Keys}) WHERE isdeleted = false");
            }
        }

        /// <summary>
        /// 给存量表补一个 NOT NULL 布尔列（带默认值，幂等）。
        /// CodeFirst 补列时不给默认值，存量行会因 NULL 违反 NOT NULL（23502），所以这里手工补。
        /// </summary>
        private static void EnsureBooleanColumn(ISqlSugarClient db, string table, string column)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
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
                return false;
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
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" integer NOT NULL DEFAULT {defaultValue}");
        }

        /// <summary>
        /// 把指定表的若干文本列改成允许为空（幂等）。CodeFirst 建表时会把 string? 建成 NOT NULL，
        /// 实测会让「失败原因 / 目标主键」等可空列在写入时报 23502。
        /// </summary>
        private static void EnsureNullableTextColumns(ISqlSugarClient db, string table, IEnumerable<string> columns)
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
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
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" varchar({length}) NULL");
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
        {
            if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
            {
                return;
            }

            db.Ado.ExecuteCommand(
                $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" text NULL");
        }

    }
}