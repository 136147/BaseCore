using Microsoft.Extensions.Options;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.JobHost.Data;

/// <summary>
/// 数据库访问入口：一个 <see cref="SqlSugarScope"/> 直连与 BaseCore 共用的那个库。
/// </summary>
public interface IJobDatabase
{
    /// <summary>SqlSugar 客户端（<see cref="SqlSugarScope"/> 线程安全，可当作单例使用）。</summary>
    ISqlSugarClient Db { get; }

    /// <summary>当前使用的连接串（日志/提示用）。</summary>
    string ConnectionString { get; }

    /// <summary>当前数据库类型。</summary>
    DbType DbType { get; }
}

/// <summary>
/// <see cref="IJobDatabase"/> 的默认实现：只读写既有表（SYS_JOB / SYS_JOB_LOG），不建表。
/// </summary>
/// <remarks>
/// 刻意不注册 <c>ISqlSugarClient</c>：BaseCore 进程内调用本工程（<c>JobHost:AutoStart=true</c>）时，
/// 全局容器里已经有 BaseCore 自己的 SqlSugar 注册，这里再注册会把它的连接串顶掉。
/// </remarks>
public sealed class JobDatabase : IJobDatabase, IDisposable
{
    private static int _idGeneratorInitialized;

    private readonly SqlSugarScope _db;

    /// <summary>构造。</summary>
    public JobDatabase(IOptions<JobHostOptions> options)
    {
        var value = options.Value;

        ConnectionString = string.IsNullOrWhiteSpace(value.ConnectionString)
            ? "Server=localhost;Database=BaseCoreDb;User Id=ywz;Password=1234;"
            : value.ConnectionString.Trim();

        DbType = ParseDbType(value.DbType);

        _db = new SqlSugarScope(new ConnectionConfig
        {
            ConfigId = "BaseCore.JobHost",
            DbLinkName = "BaseCore.JobHost",
            ConnectionString = ConnectionString,
            DbType = DbType,
            IsAutoCloseConnection = true,
            MoreSettings = new ConnMoreSettings
            {
                // 读写既有表，不缓存实体元数据，避免与 BaseCore 侧的表结构变更打架
                IsAutoRemoveDataCache = true
            }
        });

        EnsureIdGenerator();
    }

    /// <inheritdoc />
    public ISqlSugarClient Db => _db;

    /// <inheritdoc />
    public string ConnectionString { get; }

    /// <inheritdoc />
    public DbType DbType { get; }

    /// <summary>
    /// 初始化雪花 Id 生成器（SYS_JOB.Id / SYS_JOB_LOG.Id 都无自增，插入时必须自己赋值）。
    /// 幂等：BaseCore 进程内已经初始化过时（WorkerId 默认同为 1）直接复用。
    /// </summary>
    public static void EnsureIdGenerator()
    {
        if (Interlocked.Exchange(ref _idGeneratorInitialized, 1) == 1)
        {
            return;
        }

        try
        {
            YitIdHelper.SetIdGenerator(new IdGeneratorOptions(1));
        }
        catch (Exception)
        {
            // 生成器已按其它 WorkerId 初始化时忽略；此时沿用既有生成器即可
        }
    }

    /// <summary>把配置里的数据库类型名映射到 <see cref="DbType"/>。</summary>
    public static DbType ParseDbType(string? value)
    {
        var name = (value ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return DbType.PostgreSQL;
        }

        if (Enum.TryParse<DbType>(name, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return name.ToLowerInvariant() switch
        {
            "postgres" or "pgsql" or "npgsql" => DbType.PostgreSQL,
            "mssql" or "sqlserver" => DbType.SqlServer,
            "mysql" or "mariadb" => DbType.MySql,
            "oracle" => DbType.Oracle,
            "sqlite" => DbType.Sqlite,
            _ => DbType.PostgreSQL
        };
    }

    /// <inheritdoc />
    public void Dispose() => _db.Dispose();
}
