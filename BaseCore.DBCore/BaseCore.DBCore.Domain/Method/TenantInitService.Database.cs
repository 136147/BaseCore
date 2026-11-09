using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 租户初始化（partial）—— 数据库连接搬迁部分。
    /// </summary>
    /// <remarks>从 <c>TenantInitService.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class TenantInitService
    {
        #region 数据库连接（库/连接相关）

        /// <summary>
        /// 拷贝数据库连接（按连接编码去重）
        /// </summary>
        /// <remarks>
        /// 连接串在源行里已经是密文，这里原样拷过去即可（同一把 XKey 解出来的明文一致）。
        /// 模板里默认就有一条「local 本机数据库」（见 DBSeedService.EnsureDbConnectionSeeds），
        /// 所以新租户开箱即有一条可用的本机连接。
        /// </remarks>
        private static int CopyDbConnections(ISqlSugarClient db, string source, string target, decimal operatorId)
        {
            if (string.IsNullOrWhiteSpace(target) || !db.DbMaintenance.IsAnyTable("SYS_DB_CONNECTION", false))
            {
                return 0;
            }

            var rows = db.Queryable<SysDbConnection>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == source && !x.IsDeleted)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysDbConnection>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == target && !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            foreach (var row in rows)
            {
                var code = row.Code ?? string.Empty;
                if (code.Length == 0 || !existing.Add(code))
                {
                    continue;
                }

                db.Insertable(new SysDbConnection
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = row.Name,
                    DbType = row.DbType,
                    Host = row.Host,
                    DatabaseName = row.DatabaseName,
                    ConnectionString = row.ConnectionString,
                    Remark = row.Remark,
                    IsDefault = row.IsDefault,
                    IsEnabled = row.IsEnabled,
                    IsDeleted = false,
                    TenantId = target,
                    OrgId = 0,
                    CreatedId = operatorId,
                    UpdatedId = 0,
                    CreatedTime = DateTime.Now,
                    UpdatedTime = DateTime.Now,
                }).ExecuteCommand();
                inserted++;
            }

            return inserted;
        }

        #endregion
    }
}
