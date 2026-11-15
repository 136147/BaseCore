using System.ComponentModel;
using System.Reflection;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）—— 其余种子（模板租户配置 / 日志保留 / 流水号 / 数据库连接 / 导入配置 / 下线清理）（partial）。
    /// </summary>
    /// <remarks>从 <c>DBSeedService.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class DBSeedService
    {
        #region 其余种子（模板租户 / 日志保留 / 流水号 / 数据库连接 / 导入配置 / 下线清理）

        /// <summary>登录开关的配置编码（与 SingleLoginSwitch.Code、UiTenantSettingController.SingleLoginCode 同值）</summary>
        private const string TemplateSingleLoginCode = "sys.singleLogin";

        /// <summary>登录验证码开关的配置编码（与 TenantInitService.LoginCaptchaConfigCode、UiLoginSettingController.LoginCaptchaCode 同值）</summary>
        private const string TemplateLoginCaptchaCode = "sys.loginCaptcha";

        /// <summary>
        /// 模板租户（<see cref="TenantInitService.TemplateTenantCode"/>）的租户配置出厂值：缺哪条补哪条，已有行不覆盖
        /// </summary>
        /// <remarks>
        /// 租户审核通过时 <see cref="TenantInitService.Initialize"/> 会把模板租户的 SYS_CONFIG 整份拷给新租户
        /// （<c>TenantInitService.CopyConfigs</c>），所以「新租户开箱有哪些配置行」完全取决于模板里有没有这几条。
        /// 以前模板里只有页面开关顺手写出来的两条（sys.loginCaptcha / sys.singleLogin），
        /// 默认密码、令牌超时、垃圾站这些在新租户里连行都没有——页面上看到的是代码里的兜底值，想改都无处可改。
        /// Code/Name 列都是 varchar(20)，新增开关请复用 RuntimeSettingHelper / *Switch 里的常量，别手写魔法字符串。
        /// </remarks>
        private static readonly (string Code, string Name, string Value)[] TemplateConfigSeeds =
        {
            (RuntimeSettingHelper.DefaultPasswordCode, "默认密码", "123456"),
            (RuntimeSettingHelper.JwtExpiredCode, "令牌超时（分钟）", "120"),
            (TemplateLoginCaptchaCode, "登录验证码", "true"),
            (TemplateSingleLoginCode, "单点登录", "false"),
            (RuntimeSettingHelper.RecycleBinCode, "垃圾站（软删除恢复）", "false"),
            // 日志保留天数：默认 180 天，清理任务按租户读这一行（见 RuntimeSettingHelper.ResolveLogRetentionDays）
            (RuntimeSettingHelper.LogRetentionCode, "日志保留（天）", "180")
        };

        /// <summary>
        /// 给模板租户补齐租户配置（幂等：按 Code 判重，已有行原样保留，用户在基础数据页改过的值不会被冲掉）
        /// </summary>
        /// <returns>新增的行数</returns>
        public static int EnsureTemplateConfigs(ISqlSugarClient db)
        {
            var tenantCode = TenantInitService.TemplateTenantCode;

            var existing = db.Queryable<SysConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == tenantCode && !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var rows = TemplateConfigSeeds
                .Where(x => !existing.Contains(x.Code))
                .Select(x => new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    TenantId = tenantCode,
                    Code = x.Code,
                    Name = x.Name,
                    Value = x.Value,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1
                })
                .ToList();

            return rows.Count == 0 ? 0 : db.Insertable(rows).ExecuteCommand();
        }

        /// <summary>
        /// 平台作用域（TenantId=PLATFORM）的运行期配置出厂值：目前只有「日志保留（天）」一条
        /// </summary>
        /// <remarks>
        /// <para>
        /// 只补这一条的理由：其它配置（默认密码 / JWT 超时 / 验证码 / 单点登录 / 垃圾站）都有自己的页面开关，
        /// 平台行留空就回落代码兜底值；而日志保留需要平台侧有一个**可编辑的全局默认**——租户没单独配置时清理任务
        /// 读的就是平台行（见 RuntimeSettingHelper.ResolveLogRetentionDays），所以平台行要有值。
        /// </para>
        /// <para>
        /// 幂等：只补缺失行、恢复被软删的行，已有值（用户在「平台配置」页改过的天数）原样保留。
        /// </para>
        /// </remarks>
        /// <returns>新增或恢复的行数</returns>
        public static int EnsurePlatformLogRetentionConfig(ISqlSugarClient db)
        {
            const string platformScope = RuntimeSettingHelper.PlatformScope;

            // (Code, TenantId) 上有唯一索引：软删行也会占住编码，所以先按「忽略所有过滤器」查一次，
            // 命中软删行时恢复而不是再插一条（否则会撞 23505）。
            var row = db.Queryable<SysConfig>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == platformScope && x.Code == RuntimeSettingHelper.LogRetentionCode)
                .ToList()
                .FirstOrDefault();

            if (row is null)
            {
                db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    TenantId = platformScope,
                    Code = RuntimeSettingHelper.LogRetentionCode,
                    Name = RuntimeSettingHelper.LogRetentionName,
                    Value = RuntimeSettingHelper.DefaultLogRetentionDays.ToString(),
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1
                }).ExecuteCommand();
                return 1;
            }

            if (!row.IsDeleted)
            {
                return 0;
            }

            db.Updateable<SysConfig>()
                .SetColumns(x => x.IsDeleted == false)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .Where(x => x.Id == row.Id)
                .ExecuteCommand();
            return 1;
        }

        /// <summary>
        /// 补齐接口令牌编码的流水号规则（每个租户一条，缺就补；老库里的小写编码就地改成大写）
        /// </summary>
        /// <remarks>
        /// 令牌弹窗的「生成编码」按规则编码 <c>SYS_API_TOKEN</c> 取号（见 SysApiTokenController.SuggestCode），
        /// 规则不存在时服务端退回「tk + 日期 + 随机尾」。这里补一条默认规则，开箱即按流水号走；
        /// 前后缀/日期/位数可在「平台基础数据 → 流水号规则」或各租户的「流水号规则」页里改。
        /// </remarks>
        public static int EnsureApiTokenNumberRule(ISqlSugarClient db)
        {
            // 规则编码保存时会被 SysNumberRuleService.Normalize 收敛成大写，
            // 种子当年直接插库写成了小写 sys_api_token，导致手工按大写生成时报「规则不存在」。统一用大写。
            const string ruleCode = "SYS_API_TOKEN";

            var tenantCodes = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 平台自己也要一条：平台管理端「接口令牌」页的「生成编码」是在 PLATFORM 租户下取号的，
            // 平台不是 SYS_TENANT 里的一行，不补就会一直退回「tk + 日期 + 随机尾」，
            // 「日志管理 → 流水号日志」（只看 PLATFORM 行）也永远看不到记录。
            if (!tenantCodes.Contains(BrandingScope.PlatformTenantCode, StringComparer.OrdinalIgnoreCase))
            {
                tenantCodes.Add(BrandingScope.PlatformTenantCode);
            }

            var added = 0;
            foreach (var tenantCode in tenantCodes)
            {
                // 老数据迁移：同一租户下还存在小写（或大小写混杂）的同一条规则时，就地改成大写，
                // 否则界面按行上的编码取号、手工按大写取号会各查各的，永远对不上。
                // 老数据迁移：同一租户下还存在小写（或大小写混杂）的同一条规则时，就地改成大写，
                // 否则界面按行上的编码取号、手工按大写取号会各查各的，永远对不上。
                // 走 ORM 而不是裸 SQL：`now()` 只有 PostgreSQL/MySQL 有（SQL Server 是 GETDATE()、
                // Oracle 是 SYSDATE），表名列名也不该手拼（Oracle 未加引号的标识符会被折成大写）。
                db.Updateable<SysNumberRule>()
                    .SetColumns(x => x.Code == ruleCode)
                    .SetColumns(x => x.UpdatedTime == DateTime.Now)
                    .Where(x => x.TenantId == tenantCode && x.Code!.ToLower() == ruleCode.ToLower() && x.Code != ruleCode)
                    .ExecuteCommand();

                var exists = db.Queryable<SysNumberRule>()
                    .IgnoreAllFilters()
                    .Any(x => x.Code == ruleCode && x.TenantId == tenantCode);

                if (exists)
                {
                    continue;
                }

                db.Insertable(new SysNumberRule
                {
                    Id = YitIdHelper.NextId(),
                    Code = ruleCode,
                    Name = "接口令牌编码",
                    Prefix = "tk{yyMMdd}",
                    Suffix = string.Empty,
                    DateFormat = "yyMMdd",
                    SequenceDigit = 4,
                    StartSequence = 1,
                    ResetType = ResetTypeEnum.Daily,
                    Description = "申请接口令牌时点「生成编码」按这条规则取号",
                    CreatedId = 1,
                    TenantId = tenantCode,
                    OrgId = 0,
                }).ExecuteCommand();

                added++;
            }

            return added;
        }

        /// <summary>默认数据库连接的编码（本机库）</summary>
        private const string LocalConnectionCode = "local";

        /// <summary>
        /// 给每个作用域补一条「local 本机数据库」连接（平台 / 模板 / 默认租户 / 所有存量租户）
        /// </summary>
        /// <remarks>
        /// 连接串取自 appsettings 的 <c>DBConfig</c> 首条（宿主实际连的那个库），落库前用 <see cref="DbConnectionCipher"/> 加密。
        /// 幂等：同一作用域里已经有 Code=local 的行（连软删的也算）就跳过，不覆盖用户改过的值。
        /// 新租户不靠这里：它们从模板租户 BASEDATA 拷一份（见 TenantInitService.CopyDbConnections）。
        /// </remarks>
        public static int EnsureDbConnectionSeeds(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_DB_CONNECTION", false))
            {
                return 0;
            }

            var definition = DBConfigHelper.DBConfig.FirstOrDefault();
            var plainConnectionString = definition?.ConnectionString ?? string.Empty;
            var dbType = string.IsNullOrWhiteSpace(definition?.DBType) ? "PostgreSQL" : definition!.DBType.Trim();

            var scopes = new List<string?>
            {
                "PLATFORM",
                TenantInitService.TemplateTenantCode,
                DBConfigHelper.DefaultCode,
            };
            scopes.AddRange(db.Queryable<SysTenant>().IgnoreAllFilters().Where(x => !x.IsDeleted).Select(x => x.Code).ToList());

            var codes = scopes
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim().ToUpperInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (codes.Count == 0)
            {
                return 0;
            }

            // 软删的行也占着 (code, tenantid) 唯一索引，所以「存在过」就算补过，不重插
            var existed = db.Queryable<SysDbConnection>()
                .IgnoreAllFilters()
                .Where(x => x.Code == LocalConnectionCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var (host, database) = DbConnectionParser.Describe(plainConnectionString);
            var cipher = DbConnectionCipher.Encrypt(plainConnectionString);

            var inserted = 0;
            foreach (var code in codes.Where(x => !existed.Contains(x)))
            {
                db.Insertable(new SysDbConnection
                {
                    Id = YitIdHelper.NextId(),
                    Code = LocalConnectionCode,
                    Name = "本机数据库",
                    DbType = dbType,
                    Host = host,
                    DatabaseName = database,
                    ConnectionString = cipher,
                    Remark = "系统默认的本机数据库（取自 appsettings 的 DBConfig），连接串已加密保存。",
                    IsDefault = true,
                    IsEnabled = true,
                    IsDeleted = false,
                    TenantId = code,
                    OrgId = 0,
                    CreatedId = 1,
                    UpdatedId = 0,
                    CreatedTime = DateTime.Now,
                    UpdatedTime = DateTime.Now,
                }).ExecuteCommand();
                inserted++;
            }

            if (inserted > 0)
            {
                LogSaveHelper.LogSysData($"补齐数据库连接默认行（local）+{inserted} 条", "DBSeed");
            }

            return inserted;
        }

        /// <summary>
        /// 清理已下线的业务主数据残留（幂等）：租户侧三个分组及其页签/按钮与角色/用户授权、
        /// 平台「基础数据」下的 14 个业务镜像页签与平台授权、以及 14 张业务表的导入导出配置。
        /// </summary>
        /// <remarks>
        /// 这些业务不是 BaseCore 的底座能力，代码与种子已删除；老库里的行不会随种子消失，所以每次启动硬删一次。
        /// <c>BIZ_*</c> 数据表保持原样（历史数据不在这里自动销毁），需要的话由部署方手工删除。
        /// </remarks>
        public static int RemoveBizMasterData(ISqlSugarClient db)
        {
            var removed = 0;

            // 1. 平台「基础数据」侧的业务镜像页签
            if (db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
            {
                var platRows = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
                var platIds = platRows
                    .Where(x => RetiredPlatBizMenuCodes.Contains(x.Code ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                    .Select(x => x.Id)
                    .ToList();

                if (platIds.Count > 0)
                {
                    if (db.DbMaintenance.IsAnyTable("PLAT_ROLE_PERMISSION", false))
                    {
                        db.Deleteable<PlatRolePermission>().Where(x => platIds.Contains(x.MenuId)).ExecuteCommand();
                    }

                    removed += db.Deleteable<PlatMenu>().Where(x => platIds.Contains(x.Id)).ExecuteCommand();
                }
            }

            // 2. 租户侧三个分组 + 子孙页签/按钮 + 角色/用户授权
            if (db.DbMaintenance.IsAnyTable("SYS_MENU", false))
            {
                var menus = db.Queryable<SysMenu>().IgnoreAllFilters().ToList();
                var idSet = new HashSet<decimal>(menus
                    .Where(x => RetiredBizMenuCodes.Contains(x.Code ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                    .Select(x => x.Id));

                if (idSet.Count > 0)
                {
                    // 按钮挂在 MstId 上，可能有几级，转几圈到收敛
                    for (var round = 0; round < 3; round++)
                    {
                        var children = menus.Where(x => idSet.Contains(x.MstId) && !idSet.Contains(x.Id)).Select(x => x.Id).ToList();
                        if (children.Count == 0)
                        {
                            break;
                        }

                        foreach (var child in children)
                        {
                            idSet.Add(child);
                        }
                    }

                    var idList = idSet.ToList();

                    if (db.DbMaintenance.IsAnyTable("SYS_ROLE_PERMISSION", false))
                    {
                        db.Deleteable<SysRolePermission>().Where(x => idList.Contains(x.MenuId)).ExecuteCommand();
                    }

                    if (db.DbMaintenance.IsAnyTable("SYS_USER_PERMISSION", false))
                    {
                        db.Deleteable<SysUserPermission>().Where(x => idList.Contains(x.MenuId)).ExecuteCommand();
                    }

                    removed += db.Deleteable<SysMenu>().Where(x => idList.Contains(x.Id)).ExecuteCommand();
                }
            }

            // 3. 14 张业务表的导入导出配置（含字段）
            if (db.DbMaintenance.IsAnyTable("SYS_IMPORT_CONFIG", false))
            {
                var configIds = db.Queryable<SysImportConfig>().IgnoreAllFilters().ToList()
                    .Where(x => RetiredBizEntities.Contains(x.Entity ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                    .Select(x => x.Id)
                    .ToList();

                if (configIds.Count > 0)
                {
                    if (db.DbMaintenance.IsAnyTable("SYS_IMPORT_CONFIG_FIELD", false))
                    {
                        db.Deleteable<SysImportConfigField>().Where(x => configIds.Contains(x.MstId)).ExecuteCommand();
                    }

                    removed += db.Deleteable<SysImportConfig>().Where(x => configIds.Contains(x.Id)).ExecuteCommand();
                }
            }

            if (removed > 0)
            {
                LogSaveHelper.LogSysData($"清理已下线的业务主数据菜单/授权/导入配置 {removed} 行", "DBSeed");
            }

            return removed;
        }

        /// <summary>已下线的租户侧业务分组菜单编码</summary>
        private static readonly string[] RetiredBizMenuCodes = ["biz_basic", "biz_model", "biz_barcode"];

        /// <summary>已下线的平台「基础数据」业务镜像页签编码</summary>
        private static readonly string[] RetiredPlatBizMenuCodes =
        [
            "plat_bd_material", "plat_bd_supplier", "plat_bd_customer", "plat_bd_warehouse", "plat_bd_storage_bin",
            "plat_bd_prod_line", "plat_bd_workstation", "plat_bd_process", "plat_bd_routing", "plat_bd_prod_routing",
            "plat_bd_print_rule", "plat_bd_barcode_tpl", "plat_bd_barcode", "plat_bd_inventory"
        ];

        /// <summary>已下线的业务主数据实体（对应 SYS_IMPORT_CONFIG.Entity）</summary>
        private static readonly string[] RetiredBizEntities =
        [
            "BizMaterial", "BizSupplier", "BizCustomer", "BizWarehouse", "BizStorageBin",
            "BizProductionLine", "BizWorkstation", "BizProcess", "BizRouting", "BizProductRouting",
            "BizBarcodePrintRule", "BizBarcodeTemplate", "BizBarcode", "BizInventory"
        ];

        /// <summary>
        /// 组织管理的导入导出配置种子：按「租户 × 实体」缺就补一条主表配置，字段按实体元数据自动展开。
        /// </summary>
        /// <remarks>
        /// 只有主表（Type = 0）。
        /// <c>Column</c> 写实体属性名（导入接口同时认属性名与库列名，大小写不敏感），
        /// <c>Title</c> 直接取实体列上的 <c>[SugarColumn(ColumnDescription = "…")]</c>，不用在这里再抄一遍中文。
        /// <c>MatchField = "code"</c> + <c>AllowUpdate = true</c>：重复导入按业务编码更新既有行 ——
        /// 主键是雪花 ID，Excel 里没有。
        /// </remarks>
        /// <returns>本次补种的配置条数</returns>
        public static int EnsureOrgImportConfig(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_IMPORT_CONFIG", false)
                || !db.DbMaintenance.IsAnyTable("SYS_IMPORT_CONFIG_FIELD", false)
                || !db.DbMaintenance.IsAnyTable("SYS_TENANT", false))
            {
                return 0;
            }

            var tenantCodes = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (tenantCodes.Count == 0)
            {
                return 0;
            }

            var existing = db.Queryable<SysImportConfig>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => new { x.Entity, x.TenantId })
                .ToList()
                .Select(x => $"{x.TenantId}|{x.Entity}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var added = 0;

            foreach (var tenantCode in tenantCodes)
            {
                foreach (var (entity, code, name, entityType) in OrgImportSeeds)
                {
                    if (existing.Contains($"{tenantCode}|{entity}"))
                    {
                        continue;
                    }

                    var columns = ResolveImportColumns(db, entityType);
                    if (columns.Count == 0)
                    {
                        continue;
                    }

                    var config = new SysImportConfig
                    {
                        Id = YitIdHelper.NextId(),
                        Code = code,
                        Name = name,
                        Entity = entity,
                        SheetName = name,
                        Type = 0,
                        MatchField = "code",
                        AllowUpdate = true,
                        ShowButtons = true,
                        ImportEnabled = true,
                        ExportEnabled = true,
                        IsDeleted = false,
                        IsEnabled = true,
                        TenantId = tenantCode,
                        OrgId = 0,
                        CreatedId = 1,
                        CreatedTime = DateTime.Now
                    };

                    db.Insertable(config).ExecuteCommand();

                    var order = 1;
                    foreach (var (column, title, required) in columns)
                    {
                        db.Insertable(new SysImportConfigField
                        {
                            Id = YitIdHelper.NextId(),
                            MstId = config.Id,
                            Column = column,
                            Title = title,
                            Required = required,
                            OrderNo = order++,
                            ExportEnabled = true,
                            IsDeleted = false,
                            IsEnabled = true,
                            TenantId = tenantCode,
                            OrgId = 0,
                            CreatedId = 1,
                            CreatedTime = DateTime.Now
                        }).ExecuteCommand();
                    }

                    added++;
                }
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐组织管理导入配置 +{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>导入导出配置要种子的实体（组织管理）</summary>
        private static readonly (string Entity, string Code, string Name, Type Type)[] OrgImportSeeds =
        [
            ("SysOrg", "sys_org_import", "组织管理", typeof(SysOrg))
        ];

        /// <summary>导入导出配置里不该出现的框架列（主键、租户、审计、扩展位、审计人昵称）</summary>
        private static readonly HashSet<string> ImportFrameworkColumns = new(StringComparer.OrdinalIgnoreCase)
        {
            "Id", "TenantId", "OrgId", "IsDeleted", "IsEnabled",
            "CreatedId", "UpdatedId", "CreatedTime", "UpdatedTime",
            "Att1", "Att2", "Att3", "Num1", "Num2", "Num3", "Date1", "Date2", "Date3",
            "CreatedBy", "UpdatedBy"
        };

        /// <summary>
        /// 按实体元数据展开导入导出字段：跳过框架列与忽略列，标题取列描述，必填判定为「库列非空且是字符串」。
        /// </summary>
        private static List<(string Column, string Title, bool Required)> ResolveImportColumns(ISqlSugarClient db, Type entityType)
        {
            var columns = new List<(string, string, bool)>();

            try
            {
                var info = db.EntityMaintenance.GetEntityInfo(entityType);
                foreach (var column in info.Columns)
                {
                    if (column.IsIgnore || ImportFrameworkColumns.Contains(column.PropertyName))
                    {
                        continue;
                    }

                    var title = string.IsNullOrWhiteSpace(column.ColumnDescription)
                        ? column.PropertyName
                        : column.ColumnDescription!;
                    var required = !column.IsNullable && column.PropertyInfo?.PropertyType == typeof(string);

                    columns.Add((column.PropertyName, title, required));
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 解析导入配置字段失败（{entityType.Name}）");
            }

            return columns;
        }

        #endregion
    }
}
