using BaseCore.DBCore.Model.Base;
using LogHelper;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// 版本化结构脚本执行器（仅在 <c>BaseCore:Schema:Mode=Migrate</c> 时生效）
    /// </summary>
    /// <remarks>
    /// <para>规则：</para>
    /// <list type="number">
    /// <item><description>脚本目录：<c>sql/schema/{dialect}</c>（dialect = postgresql / mysql / sqlserver / oracle），
    /// 可用环境变量 <c>BASECORE_SCHEMA_SCRIPTS</c> 指到别处；按文件名排序执行；</description></item>
    /// <item><description>已应用的脚本记录在 <c>SYS_SCHEMA_VERSION</c>，重复启动不会重跑；</description></item>
    /// <item><description>脚本内容变了但库里记录的是旧校验和 → 直接抛错（防“改了脚本没人知道”）；</description></item>
    /// <item><description>一个脚本一个事务，执行失败 → 回滚并中断启动（不带病上线）。</description></item>
    /// <item><description>逃生阀：环境变量 <c>BASECORE_SKIP_MIGRATE=1</c> 时整个建库流程跳过。</description></item>
    /// </list>
    /// </remarks>
    public static class SchemaMigrator
    {
        /// <summary>
        /// 脚本目录覆盖（便于私有化部署把脚本放在容器外）
        /// </summary>
        public const string ScriptsEnvironmentVariable = "BASECORE_SCHEMA_SCRIPTS";

        /// <summary>
        /// 执行所有未应用的脚本
        /// </summary>
        public static void Apply(ISqlSugarClient db)
        {
            if (BaseCoreRuntime.SchemaMode != BaseSchemaMode.Migrate)
            {
                return;
            }

            // 记录表必须先存在（它自己不进脚本目录，避免“记录表靠脚本建”的鸡生蛋问题）
            db.CodeFirst.InitTables(typeof(SysSchemaVersion));

            var scripts = DiscoverScripts(db.CurrentConnectionConfig.DbType);
            if (scripts.Count == 0)
            {
                Console.Error.WriteLine(
                    $"[BaseCore] BaseCore:Schema:Mode=Migrate，但没找到 {GetDialectFolder(db.CurrentConnectionConfig.DbType)} 的版本化脚本目录。" +
                    "若只想增量建表，请把 Mode 设为 Ensure；脚本可放在 sql/schema/{dialect}/ 或用 " +
                    $"{ScriptsEnvironmentVariable} 指定目录。");
                return;
            }

            var applied = db.Queryable<SysSchemaVersion>()
                .ToList()
                .ToDictionary(x => x.ScriptName, StringComparer.OrdinalIgnoreCase);

            var executed = 0;
            foreach (var script in scripts)
            {
                var checksum = ComputeChecksum(script.Sql);

                if (applied.TryGetValue(script.Name, out var row))
                {
                    if (!string.Equals(row.Checksum, checksum, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"[BaseCore] 版本化脚本 {script.Name} 的内容已被修改（库内校验和 {row.Checksum}，当前文件 {checksum}）。" +
                            "已应用的脚本必须保持不可变：请新增一个脚本做增量，而不是改历史脚本。");
                    }

                    continue;
                }

                ApplyScript(db, script, checksum);
                executed++;
            }

            LogSaveHelper.LogSysData(
                "数据库结构脚本执行完成",
                $"dialect={GetDialectFolder(db.CurrentConnectionConfig.DbType)}，本次执行 {executed} 个，跳过 {scripts.Count - executed} 个。");
        }

        private static void ApplyScript(ISqlSugarClient db, VersionedScript script, string checksum)
        {
            var result = db.Ado.UseTran(() =>
            {
                db.Ado.ExecuteCommand(script.Sql);

                db.Insertable(new SysSchemaVersion
                {
                    ScriptName = script.Name,
                    Checksum = checksum,
                    AppliedAt = DateTime.Now,
                    AppliedBy = $"{Environment.MachineName}/{Environment.UserName}",
                }).ExecuteCommand();
            });

            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(
                    $"[BaseCore] 版本化脚本 {script.Name} 执行失败，已回滚并中断启动：" +
                    $"{result.ErrorMessage}", result.ErrorException);
            }

            LogSaveHelper.LogSysData("应用数据库结构脚本", $"{script.Name}（{checksum}）");
        }

        private static List<VersionedScript> DiscoverScripts(DbType dbType)
        {
            var dialect = GetDialectFolder(dbType);
            var roots = new[]
            {
                Environment.GetEnvironmentVariable(ScriptsEnvironmentVariable),
                Path.Combine(AppContext.BaseDirectory, "sql", "schema", dialect),
                // dotnet run / bin/{Debug|Release}/net10.0 下运行时，脚本在仓库根的 sql/ 目录
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "sql", "schema", dialect)),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "sql", "schema", dialect)),
            };

            var directory = roots
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => Path.GetFullPath(x!))
                .FirstOrDefault(Directory.Exists);

            if (directory is null)
            {
                return [];
            }

            return Directory.GetFiles(directory, "*.sql", SearchOption.TopDirectoryOnly)
                .OrderBy(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase)
                .Select(path => new VersionedScript(
                    Path.GetFileName(path),
                    File.ReadAllText(path, Encoding.UTF8)))
                .ToList();
        }

        /// <summary>
        /// SqlSugar 方言 → 脚本目录名
        /// </summary>
        public static string GetDialectFolder(DbType dbType) => dbType switch
        {
            DbType.PostgreSQL => "postgresql",
            DbType.MySql or DbType.MySqlConnector => "mysql",
            DbType.SqlServer => "sqlserver",
            DbType.Oracle => "oracle",
            DbType.Sqlite => "sqlite",
            _ => dbType.ToString().ToLowerInvariant(),
        };

        /// <summary>
        /// 脚本内容 SHA256（大写十六进制）
        /// </summary>
        public static string ComputeChecksum(string sql)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sql));
            return Convert.ToHexString(bytes);
        }

        private sealed record VersionedScript(string Name, string Sql);
    }
}
