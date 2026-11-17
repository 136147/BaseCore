using System.Text.RegularExpressions;

namespace BaseCore.Biz.Domain;

/// <summary>
/// 报表 SQL 只读校验（服务端最后一道闸）
/// </summary>
/// <remarks>
/// <para>报表数据集允许管理员写 SQL，等于把查询能力直接交给页面，所以必须在执行前做静态校验：</para>
/// <list type="bullet">
/// <item>只允许单条 <c>SELECT</c> / <c>WITH</c> 查询，禁止分号拼接多语句；</item>
/// <item>禁止所有写操作与 DDL（INSERT/UPDATE/DELETE/MERGE/TRUNCATE/CREATE/ALTER/DROP/GRANT/REVOKE/COPY/CALL/DO/SET/RESET/LOCK/VACUUM/ANALYZE）；</item>
/// <item>禁止注释（<c>--</c>、<c>/* */</c>）与 <c>SELECT ... INTO</c>，避免拼接绕过；</item>
/// <item>禁止 PostgreSQL 的文件/大对象/网络/延时函数（<c>pg_sleep</c>、<c>dblink</c>、<c>lo_import</c>、<c>lo_export</c>、<c>pg_read_file</c> 等）。</item>
/// </list>
/// <para>执行时还会套一层只读事务 + 行数截断 + 超时，静态校验只是第一道。</para>
/// </remarks>
public static class ReportSqlGuard
{
    /// <summary>SQL 最大长度</summary>
    public const int MaxLength = 20000;

    private static readonly string[] ForbiddenKeywords =
    [
        "insert", "update", "delete", "merge", "truncate", "create", "alter", "drop", "grant", "revoke",
        "copy", "call", "do", "set", "reset", "lock", "vacuum", "analyze", "refresh", "reindex",
        "discard", "cluster", "explain", "listen", "notify", "load", "handler", "prepare", "execute",
        "deallocate"
    ];

    private static readonly string[] ForbiddenFunctions =
    [
        "pg_sleep", "pg_read_file", "pg_read_binary_file", "pg_ls_dir", "pg_stat_file",
        "lo_import", "lo_export", "lo_create", "lo_unlink", "dblink", "dblink_exec",
        "pg_terminate_backend", "pg_cancel_backend", "pg_reload_conf", "pg_rotate_logfile",
        "set_config", "current_setting", "pg_write_file", "convert_from"
    ];

    /// <summary>
    /// 校验 SQL 是否允许执行
    /// </summary>
    /// <param name="sql">SQL 原文</param>
    /// <param name="message">失败原因（成功时为空）</param>
    /// <returns>true = 通过</returns>
    public static bool Validate(string? sql, out string message)
    {
        message = string.Empty;
        if (string.IsNullOrWhiteSpace(sql))
        {
            message = "SQL 不能为空。";
            return false;
        }

        var text = sql.Trim();
        if (text.Length > MaxLength)
        {
            message = $"SQL 过长（上限 {MaxLength} 字符）。";
            return false;
        }

        // 去掉字符串字面量与双引号标识符，避免把 '--' / 'delete' 这样的内容误判成语法
        var stripped = StripLiterals(text);

        var head = stripped.TrimStart();
        if (!(head.StartsWith("select", StringComparison.OrdinalIgnoreCase)
              || head.StartsWith("with", StringComparison.OrdinalIgnoreCase)))
        {
            message = "只允许 SELECT / WITH 查询。";
            return false;
        }

        // 末尾最多一个分号；中间出现分号即多语句
        var body = stripped.TrimEnd();
        if (body.EndsWith(';'))
        {
            body = body[..^1].TrimEnd();
        }

        if (body.Contains(';'))
        {
            message = "只允许单条语句，不能使用分号拼接。";
            return false;
        }

        if (text.Contains("--", StringComparison.Ordinal) || text.Contains("/*", StringComparison.Ordinal))
        {
            message = "SQL 中不允许使用注释。";
            return false;
        }

        foreach (var keyword in ForbiddenKeywords)
        {
            if (Regex.IsMatch(body, $@"(?<![\w$]){Regex.Escape(keyword)}(?![\w$])", RegexOptions.IgnoreCase))
            {
                message = $"SQL 中不允许出现写操作或 DDL 关键字：{keyword.ToUpperInvariant()}。";
                return false;
            }
        }

        foreach (var function in ForbiddenFunctions)
        {
            if (Regex.IsMatch(body, $@"(?<![\w$]){Regex.Escape(function)}(?![\w$])", RegexOptions.IgnoreCase))
            {
                message = $"SQL 中不允许调用系统函数：{function}。";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 把单条 SQL 包一层行数限制（各数据库语法不同）
    /// </summary>
    /// <param name="sql">原始 SQL（已通过校验）</param>
    /// <param name="dbType">数据库类型</param>
    /// <param name="limit">目标行数（调用方传 RowLimit + 1 用于判断截断）</param>
    /// <returns>可执行的 SQL</returns>
    public static string WrapLimit(string sql, DbType dbType, int limit) => WrapQuery(sql, dbType, null, null, limit);

    /// <summary>
    /// 把单条 SQL 包一层「列筛选 + 排序 + 行数限制」。
    /// </summary>
    /// <remarks>
    /// 报表结果列是运行时才知道的，所以列筛选不能在原始 SQL 里写死，只能在外面套一层
    /// <c>SELECT * FROM (原始 SQL) AS bc_report WHERE … ORDER BY …</c>。
    /// 子句片段由调用方拼好（列名必须先用 <see cref="QuoteIdentifier"/> 转义），本方法只管各库的行数语法差异。
    /// </remarks>
    /// <param name="sql">原始 SQL（已通过校验）</param>
    /// <param name="dbType">数据库类型</param>
    /// <param name="whereSql">WHERE 条件（不带 WHERE 关键字；空 = 不筛选）</param>
    /// <param name="orderBySql">ORDER BY 片段（不带 ORDER BY 关键字；空 = 不排序）</param>
    /// <param name="limit">目标行数</param>
    /// <returns>可执行的 SQL</returns>
    public static string WrapQuery(string sql, DbType dbType, string? whereSql, string? orderBySql, int limit)
    {
        var inner = sql.Trim().TrimEnd(';');
        var filter = string.IsNullOrWhiteSpace(whereSql) ? string.Empty : " WHERE " + whereSql;
        var order = string.IsNullOrWhiteSpace(orderBySql) ? string.Empty : " ORDER BY " + orderBySql;

        return dbType switch
        {
            DbType.SqlServer => $"SELECT TOP ({limit}) * FROM ({inner}) AS bc_report{filter}{order}",
            DbType.Oracle => $"SELECT * FROM (SELECT * FROM ({inner}) bc_report{filter}{order}) WHERE ROWNUM <= {limit}",
            _ => $"SELECT * FROM ({inner}) AS bc_report{filter}{order} LIMIT {limit}"
        };
    }

    /// <summary>
    /// 结果列名是否可以直接拼进 SQL（只允许字母/数字/下划线/美元符，首字符非数字，长度 ≤ 64）。
    /// 报表结果的列名来自数据集 SQL，前端会原样回传，必须当成不可信输入处理。
    /// </summary>
    /// <remarks>
    /// 这里必须放行中文等 Unicode 字母：数据集 SQL 常给列起中文别名
    /// （<c>select username as "账号" from sys_user</c>），结果列名就是「账号」，
    /// 前端列的 key 也是它。只按 ASCII 校验会让这些报表的列筛选/排序被静默丢掉，
    /// 表现就是「搜索行填了没反应」。真正的安全边界是「引号/反引号/分号/空白/注释符一律不允许」，
    /// 拼进 SQL 时还会由 <see cref="QuoteIdentifier"/> 加引号。
    /// </remarks>
    /// <param name="name">列名 / 排序字段</param>
    /// <returns>true = 安全</returns>
    public static bool IsSafeIdentifier(string? name)
        => !string.IsNullOrWhiteSpace(name) && IdentifierRegex.IsMatch(name.Trim());

    /// <summary>
    /// 按数据库类型给标识符加引号（调用前先用 <see cref="IsSafeIdentifier"/> 校验）
    /// </summary>
    /// <param name="name">列名</param>
    /// <param name="dbType">数据库类型</param>
    /// <returns>带引号的列名</returns>
    public static string QuoteIdentifier(string name, DbType dbType)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return dbType switch
        {
            DbType.MySql => "`" + trimmed + "`",
            DbType.SqlServer => "[" + trimmed + "]",
            _ => "\"" + trimmed + "\""
        };
    }

    /// <summary>
    /// 把列名转成「文本」再比较：报表列类型五花八门（数值/日期/布尔），
    /// 统一 CAST 成文本做 LIKE，用户输入 2026-11 也能命中带时分秒的时间列。
    /// </summary>
    /// <param name="name">列名（已校验）</param>
    /// <param name="dbType">数据库类型</param>
    /// <returns>CAST 表达式</returns>
    public static string CastAsText(string name, DbType dbType)
    {
        var column = QuoteIdentifier(name, dbType);
        return dbType switch
        {
            DbType.MySql => $"CAST({column} AS CHAR)",
            DbType.SqlServer => $"CAST({column} AS NVARCHAR(MAX))",
            DbType.Oracle => $"CAST({column} AS VARCHAR2(4000))",
            DbType.Sqlite => $"CAST({column} AS TEXT)",
            _ => $"CAST({column} AS VARCHAR)"
        };
    }

    /// <summary>列名/排序字段的安全标识符校验（不含引号、分号、空格与注释符；允许中文等 Unicode 字母）</summary>
    private static readonly Regex IdentifierRegex = new(@"^[\p{L}_][\p{L}\p{N}_$]{0,63}$", RegexOptions.Compiled);

    /// <summary>
    /// 去掉单引号字符串与双引号标识符，便于做关键字匹配
    /// </summary>
    private static string StripLiterals(string sql)
    {
        var builder = new System.Text.StringBuilder(sql.Length);
        var quote = '\0';

        for (var i = 0; i < sql.Length; i++)
        {
            var ch = sql[i];

            if (quote != '\0')
            {
                if (ch == quote)
                {
                    // SQL 里两个连续引号表示转义
                    if (i + 1 < sql.Length && sql[i + 1] == quote)
                    {
                        builder.Append(' ');
                        i++;
                        continue;
                    }

                    quote = '\0';
                }

                builder.Append(' ');
                continue;
            }

            if (ch is '\'' or '"')
            {
                quote = ch;
                builder.Append(' ');
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }
}
