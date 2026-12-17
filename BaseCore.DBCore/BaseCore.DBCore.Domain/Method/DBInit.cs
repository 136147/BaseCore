using BaseCore.DBCore.Domain;
using BaseCore.Shared;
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
    /// 初始化
    /// </summary>
    public static partial class DBInit
    {
        /// <summary>
        /// 初始化数据库表，可以在这里调用 SqlSugar 的 CodeFirst.InitTables 方法来创建数据库表
        /// </summary>
        public static void InitDBTable()
        {
            // 建库模式（BaseCore:Schema:Mode）：
            //   None    = 完全不碰库（消费方自己管表结构，只借用底座的类与鉴权）；
            //   Ensure  = 历史行为：增量建表/补列 + 幂等种子；
            //   Migrate = 在 Ensure 之上先跑 sql/schema/{dialect} 的版本化脚本（失败中断启动）。
            // 环境变量 BASECORE_SKIP_MIGRATE=1 等价于 None（数据库结构损坏时的逃生阀）。
            var schemaMode = BaseCoreRuntime.SchemaMode;
            if (schemaMode == BaseSchemaMode.None)
            {
                LogSaveHelper.LogSysData("跳过建库（BaseCore:Schema:Mode=None）", "宿主不会建表、补列或写入任何种子数据。");
                return;
            }

            if (schemaMode == BaseSchemaMode.Migrate)
            {
                // 迁移失败必须让启动失败：带病运行会把“缺列”变成更难查的业务数据错误
                using var migrationDb = ConnInit.GetDbNew();
                SchemaMigrator.Apply(migrationDb);
            }

            // 增量建表/补列：InitDB 只在首次启动跑一次（AInitDB.txt 存在就跳过），
            // 已有库升级上来时不会自动建出“后加的实体表”，也不会补齐“后加的列”，所以这里单独补一次。
            // CodeFirst.InitTables 对已存在的表会走 ExistLogic 补列（ADD COLUMN），不会删列/改已有列。
            // 每个实体单独 try：一个实体失败不影响其它实体的补建（以前只包一个 try，失败就整段跳过）。
            foreach (var incrementalEntity in new[] { typeof(SysUserGridPref), typeof(SysGridDefault), typeof(SysUserQueryPref), typeof(ApiAccessLog), typeof(SysOperationLog), typeof(SysBranding), typeof(SysImportConfig), typeof(SysImportConfigField), typeof(SysTenant), typeof(SysMenu), typeof(PlatMenu), typeof(SysApp), typeof(SysApiToken), typeof(SysOnline), typeof(SysDbConnection), typeof(SysReportDataset), typeof(SysReport), typeof(SysReportSubscription), typeof(SysReportSubscriptionLog), typeof(SysReportFavorite), typeof(SysReportComponent), typeof(SysReportShare), typeof(SysOutbox), typeof(SysMqInbox), typeof(SysJob), typeof(SysJobLog), typeof(SysPrintTemplate), typeof(SysPrintTask), typeof(SysPrintLog), typeof(SysMessageTemplate), typeof(SysMessageTemplateAction), typeof(SysMessageSubscription), typeof(SysMessageSubscriptionTarget), typeof(SysMessage), typeof(SysMessageLog), typeof(SysMessageChannel), typeof(PlatMaterialIndustry), typeof(PlatMaterialCategory), typeof(PlatMaterial), typeof(PlatMaterialAttr), typeof(PlatMaterialAttrValue), typeof(SysUserSetting), typeof(SysAppRelease) })
            {
                try
                {
                    using var schemaDb = ConnInit.GetDbNew();
                    schemaDb.CodeFirst.InitTables(incrementalEntity);
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, $"[降级] 增量建表失败（{incrementalEntity.Name}）");
                }
            }

            // 全量建表 + 内置种子（InitDB）：**必须排在增量建表之后、所有「补齐 / 迁移 / 演示账号」之前**。
            // 2026-11 修的一个连锁问题：顺序反了（原来这段在文件末尾）会让空库首次启动只建出上面那 36 张增量表，
            // 后面的菜单补齐、字典、品牌、演示账号全部打在半成品库上（一路 42P01 降级：[降级] 初始化演示账号失败、
            // 字典/品牌为空、平台菜单重复），要等第二次启动「全量建表」跑完才补齐。
            // 前移之后一次启动就把 58 张表建全、内置种子一次写全。
            // AInitDB.txt 是「输出目录」级标记，并不跟数据库绑定：换库（改 DBConfig 连接串）、重建库、
            // 或者消费方首次接入底座时，bin 目录里遗留的旧标记会让全量建表被整体跳过 —— 所以标记命中后
            // 还要确认目标库里真的有核心表（CoreTablesInitialized），缺就照常补跑一次全量初始化。
            // 同步执行：启动阶段就把表结构和种子数据准备好（失败由 catch 降级记日志，不阻断启动）。
            if (DBConfigHelper.InitDB && !(CheckWriteDbInitOK() && CoreTablesInitialized()))
            {
                try
                {
                    using var initDb = ConnInit.GetDbNew();

                    // 获取所有 .Model 结尾的 DLL 里需要初始化的实体类型（反射扫描）
                    var listAs = ModelAssemblyLoader.GetModelAssemblies();

                    initDb.InitTablesWithSugarTables(listAs);

                    // 内置种子：默认租户/组织/角色/管理员/菜单/平台菜单/角色授权等（内部按库里是否已有租户幂等跳过）
                    InitSysData(initDb).GetAwaiter().GetResult();

                    WriteDbInitOK();
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "[降级] 初始化数据库表失败");
                }
            }

            // 消息中心改主子表：模板的按钮动作、订阅的订阅人/角色各自独立成子表。
            // 老库升级上来时子表是空的，这里按主表现有的缓存列/旧订阅行幂等回填一次；
            // 必须放在上面的增量建表之后（子表不存在时这里会失败并降级记日志）。
            try
            {
                MigrateMessageCenterMasterDetail();
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 迁移消息中心主子表失败");
            }

            // 报表布局编号收敛 + 旧布局清理（2026-11，只跑一次）：
            //   旧口径 0 表格 / 1 图表 / 2 画布 / 3 类 Excel  →  新口径 0 表格 / 1 画布（以后再加类型往 2 排）。
            // 「图表」从来没有可用的设计入口（ChartDef 没有任何界面能写）；「类 Excel」那套单元格模板问题太多，
            // 设计器（SheetDesign.razor）、渲染组件（ReportSheet.razor）与模板模型已整体删除。
            // 这两类报表既没有渲染器也没有设计入口，改回「表格」只会留下一条打不开的空报表，所以连带子表清掉。
            // **必须用 SYS_CONFIG 标记只跑一次**：收敛之后「布局 1」就是画布，再按旧口径删一遍会把用户的看板全删了。
            try
            {
                using var layoutDb = ConnInit.GetDbNew();
                const string layoutMarkerCode = "sys.reportLayout";
                var migrated = layoutDb.Ado.GetInt(
                    $"SELECT COUNT(*) FROM sys_config WHERE code = '{layoutMarkerCode}' AND isdeleted = false");

                if (migrated == 0)
                {
                    var doomed = "SELECT id FROM sys_report WHERE layoutmode IN (1, 3)";
                    var dropped = layoutDb.Ado.GetInt($"SELECT COUNT(*) FROM ({doomed}) AS t");

                    // 破坏性迁移的留痕（P1-6）：删之前把**整行**（含画布/列定义 JSON）导一份 JSON 落到
                    // Data/report-archive/，出问题时能按 id 手工插回去。删完之后库里就没有这些内容了，
                    // 事后补备份没有意义——所以归档必须在任何一条 DELETE 之前完成。
                    var archivePath = ArchiveDoomedReports(layoutDb);

                    // 每张子表删了多少行都记下来：只报「总共删了 N 个报表」看不出级联影响面
                    var removedCounts = new List<string>();
                    foreach (var sql in new[]
                             {
                                 $"DELETE FROM sys_report_share WHERE reportid IN ({doomed})",
                                 $"DELETE FROM sys_report_favorite WHERE reportid IN ({doomed})",
                                 $"DELETE FROM sys_report_subscription WHERE reportid IN ({doomed})",
                                 $"DELETE FROM sys_report_subscription_log WHERE reportid IN ({doomed})",
                                 $"DELETE FROM sys_report WHERE layoutmode IN (1, 3)"
                             })
                    {
                        try
                        {
                            var affected = layoutDb.Ado.ExecuteCommand(sql);
                            var table = sql.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2) ?? "?";
                            removedCounts.Add($"{table}={affected}");
                        }
                        catch (Exception ex)
                        {
                            removedCounts.Add($"{sql.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2) ?? "?"}=失败");
                            LogSaveHelper.LogSaveError(ex, "[降级] 清理已取消布局的报表子表失败：" + sql);
                        }
                    }

                    // 画布从 2 收敛到 1：2 在新口径里已经不是合法布局，这条 UPDATE 天然幂等。
                    var renamed = layoutDb.Ado.ExecuteCommand("UPDATE sys_report SET layoutmode = 1 WHERE layoutmode = 2");

                    // 字典项不会因为枚举成员被删而自动消失（种子只做 upsert/改名，不清存量）：
                    // 按 **code** 判重而不是 value —— 种子可能已经把 Canvas 的 value 改成 1，
                    // 那时再按 value IN ('1','3') 删就会把「画布」这一项一起删掉。
                    layoutDb.Ado.ExecuteCommand(
                        "DELETE FROM sys_param WHERE code NOT IN ('Table', 'Canvas') AND mstid IN (SELECT id FROM sys_param_type WHERE UPPER(code) = 'REPORT_LAYOUT_MODE')");
                    var dictRenamed = layoutDb.Ado.ExecuteCommand(
                        "UPDATE sys_param SET value = '1' WHERE code = 'Canvas' AND value <> '1' AND mstid IN (SELECT id FROM sys_param_type WHERE UPPER(code) = 'REPORT_LAYOUT_MODE')");

                    layoutDb.Insertable(new SysConfig
                    {
                        Id = YitIdHelper.NextId(),
                        TenantId = RuntimeSettingHelper.PlatformScope,
                        Code = layoutMarkerCode,
                        Name = "报表布局编号收敛",
                        Value = "1",
                        IsDeleted = false,
                        CreatedTime = DateTime.Now
                    }).ExecuteCommand();

                    LogSaveHelper.LogSysData("报表布局收敛为 0 表格 / 1 画布",
                        $"已清掉 {dropped} 个旧布局（图表 / 类 Excel）报表（{string.Join("，", removedCounts)}），"
                        + $"{renamed} 个看板由 layoutMode=2 改为 1，{dictRenamed} 条字典项 value 改为「1」，"
                        + $"删除前的整行归档：{archivePath ?? "写归档失败或无数据（详见上面的错误日志）"}。");
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 收敛报表布局编号「0 表格 / 1 画布」失败");
            }

            // 在线用户表的「连接ID」列已经废弃：SignalR / WebSocket 的连接 id 只活在内存注册表
            // （InternalSocketRegistry）里，从来没有人往 SYS_ONLINE 写过这一列——它永远不会取值，
            // 留在库里只是白占一列（列设置里还会被当成可添加字段列出来）。
            // 实体里已经删掉该属性，这里把存量库上的列一并清掉（幂等）。
            try
            {
                using var onlineDb = ConnInit.GetDbNew();
                DropColumnIfExists(onlineDb, "sys_online", "connectionid");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 清理在线用户表废弃列「连接ID」失败");
            }

            // 消息中心的「主题编码」列已废弃（模板/订阅按 TemplateId + 按钮动作挂，站内消息只记来源）：
            // 模板、订阅两张表上它是 NOT NULL，留着会让新行插入直接失败，所以存量库必须真删列。
            // 索引 index_<表>_Topic 建在这一列上，随列一起被数据库丢掉。
            try
            {
                using var topicDb = ConnInit.GetDbNew();
                DropColumnIfExists(topicDb, "sys_message", "topiccode");
                DropColumnIfExists(topicDb, "sys_message_log", "topiccode");
                DropColumnIfExists(topicDb, "sys_message_template", "topiccode");
                DropColumnIfExists(topicDb, "sys_message_subscription", "topiccode");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 清理消息中心废弃列「主题编码」失败");
            }

            // 菜单「切换时刷新界面」列：CodeFirst 给存量表补 NOT NULL 布尔列时，因为已有行是 NULL 会直接失败（23502），
            // 所以先用带 DEFAULT 的 ADD COLUMN IF NOT EXISTS 补上；补过之后上面的 InitTables 就不会再尝试加列。
            try
            {
                using var flagDb = ConnInit.GetDbNew();
                EnsureBooleanColumn(flagDb, "sys_menu", "isrefreshonswitch");
                EnsureBooleanColumn(flagDb, "plat_menu", "isrefreshonswitch");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐菜单「切换时刷新界面」列失败");
            }

            // 菜单「记录操作日志」列（只对按钮有意义，默认 true）：后加的 NOT NULL 布尔列，
            // 存量行必须先落默认值 true（老按钮一直都有日志），否则 CodeFirst 补列会因 23502 失败。
            try
            {
                using var logOpDb = ConnInit.GetDbNew();
                EnsureBooleanColumn(logOpDb, "sys_menu", "islogoperation", true);
                EnsureBooleanColumn(logOpDb, "plat_menu", "islogoperation", true);
                BackfillQueryButtonLogSwitch(logOpDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐菜单「记录操作日志」列失败");
            }

            // 菜单「是否启用」列由 BaseEntity.IsEnabled 提供（建表起就存在），老库无需补列。

            // 菜单「打开方式」列（0=页签打开 1=新窗口打开）：同样是后加的 NOT NULL 数字列，
            // 存量行必须先落默认值 0（=老行为：都在页签里打开），否则 CodeFirst 补列会因 23502 失败。
            try
            {
                using var openModeDb = ConnInit.GetDbNew();
                EnsureIntColumn(openModeDb, "sys_menu", "openmode", 0);
                EnsureIntColumn(openModeDb, "plat_menu", "openmode", 0);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐菜单「打开方式」列失败");
            }

            // 菜单编码列宽：建库时 SYS_MENU.Code / PLAT_MENU.Code 是 varchar(20)，实体调到 50 之后
            // CodeFirst 不会改已有列的类型（它只 ADD COLUMN），老库上再插超过 20 字符的编码照样 22001。
            // 所以这里显式加宽一次：幂等、只加宽不收窄，宽度已够时什么都不做。
            try
            {
                using var menuCodeDb = ConnInit.GetDbNew();
                EnsureVarcharColumnLength(menuCodeDb, "sys_menu", "code", MenuCodeMaxLength);
                EnsureVarcharColumnLength(menuCodeDb, "plat_menu", "code", MenuCodeMaxLength);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 加宽菜单编码列（code）失败");
            }

            // 菜单权限码统一成「snake(控制器名):动作」：编号列加宽之后，历史上为绕开 20 字符限制而用的
            // 短码别名（sys_op_log / plat_api_log / plat_file / dbconn_list …）一律作废。
            // 只改名不插行，角色授权按 MenuId 关联所以不受影响；幂等，新建库上不做任何事。
            try
            {
                using var menuCodeRenameDb = ConnInit.GetDbNew();
                MigrateMenuPermissionCodes(menuCodeRenameDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 统一菜单权限码失败");
            }

            // 「是否可见」的出厂口径（MenuButtonDefaults）：敏感按钮（删除日志等）不该画界面入口。
            // 存量库的按钮行都是历史种子建的（IsVisible = true），这里按规范化之后的权限码一次性关掉入口；
            // 接口调用与角色授权不受影响（「可见」不参与授权）。跑完写标记，之后用户手工拨回去不会再被改回来。
            try
            {
                using var hiddenButtonDb = ConnInit.GetDbNew();
                BackfillHiddenButtons(hiddenButtonDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 回填隐藏按钮失败");
            }

            // 接口令牌的「运行账号」列：后加的列，InitDB=false 的部署不会走 CodeFirst，必须显式补；
            // 再把存量令牌的运行账号一次性补成签发人（升级前它们就是以签发人身份调用的，行为不变）。
            try
            {
                using var apiTokenDb = ConnInit.GetDbNew();
                EnsureNullableDecimalColumn(apiTokenDb, "sys_api_token", "userid");
                BackfillApiTokenRunUser(apiTokenDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐接口令牌「运行账号」列失败");
            }

            // 角色的「数据范围」列：同样是后加的 NOT NULL 列，存量行必须先有默认值（1=全部数据），
            // 否则 CodeFirst 补列会因 23502 失败，老角色也就拿不到一个可用的数据范围。
            try
            {
                using var roleDb = ConnInit.GetDbNew();
                EnsureIntColumn(roleDb, "sys_role", "datascope", 1);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐角色「数据范围」列失败");
            }

            // 用户的「数据范围」列：与角色范围并行叠加（默认 0=不设置，只看角色），
            // 存量用户默认 0，保证升级后行为完全不变。
            try
            {
                using var userScopeDb = ConnInit.GetDbNew();
                EnsureIntColumn(userScopeDb, "sys_user", "datascope", 0);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐用户「数据范围」列失败");
            }

            // 定时任务的「授权方式」列（0=无 / 1 Bearer / 2 自定义请求头 / 3 Basic）：后加的 NOT NULL 数字列，
            // 存量任务必须先落默认值 0（=老行为：不带授权头），否则 CodeFirst 补列会因 23502 失败。
            // AuthToken / AuthHeaderName 两列可空，CodeFirst 直接补即可。
            try
            {
                using var jobAuthDb = ConnInit.GetDbNew();
                EnsureIntColumn(jobAuthDb, "sys_job", "authtype", 0);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐定时任务「授权方式」列失败");
            }

            // 定时任务的「运行状态」列（0 正常 / 1 执行中）：同样是后加的 NOT NULL 数字列，
            // 存量行要先落默认值 0，否则 CodeFirst 补列报 23502。RUNNINGSINCE / RUNNOWTIME 可空，
            // 但 InitDB=false 的部署不会走 CodeFirst（见上面 InitTables 的条件），所以两列也要显式补，
            // 否则后台与调度服务一 SELECT 这三列就报 42703。
            try
            {
                using var jobRuntimeDb = ConnInit.GetDbNew();
                EnsureIntColumn(jobRuntimeDb, "sys_job", "runtimestatus", 0);
                EnsureNullableDateTimeColumns(jobRuntimeDb, "sys_job", ["runningsince", "runnowtime"]);
                EnsureNullableVarcharColumn(jobRuntimeDb, "sys_job", "baseurl", 300);
                // 执行日志的「完整请求地址 / 传入参数」：排查问题靠这两列，后加的列同样要显式补
                EnsureNullableVarcharColumn(jobRuntimeDb, "sys_job_log", "fullurl", 500);
                EnsureNullableTextColumn(jobRuntimeDb, "sys_job_log", "requestparams");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐定时任务「运行状态」列失败");
            }

            // 消息中心的「按钮动作」列：模板与订阅都靠它把「哪个按钮动作」和「发什么通知」绑定起来。
            // InitDB=false 的部署不会走 CodeFirst 补列，不显式补的话两条 SELECT 都会报 42703。
            try
            {
                using var messageDb = ConnInit.GetDbNew();
                EnsureNullableVarcharColumn(messageDb, "sys_message_template", "actioncode", 100);
                EnsureNullableVarcharColumn(messageDb, "sys_message_subscription", "actioncode", 100);
                // 多动作绑定：模板/订阅都可以一次挂多个按钮动作（JSON 数组文本）。
                EnsureNullableTextColumn(messageDb, "sys_message_template", "actioncodes");
                EnsureNullableTextColumn(messageDb, "sys_message_subscription", "actioncodes");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐消息中心「按钮动作」列失败");
            }

            // 报表分享的「过期时间」列（可空）：分享链接默认 30 天到期（见 SysReportShareDefaults）。
            // InitDB=false 的部署不会走 CodeFirst 补列，不显式补的话分享查询与匿名打开都会报 42703。
            try
            {
                using var reportShareDb = ConnInit.GetDbNew();
                EnsureNullableDateTimeColumns(reportShareDb, "sys_report_share", ["expirestime"]);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐报表分享「过期时间」列失败");
            }

            // 导入配置明细的「是否导出数据」列：敏感列（初始密码等）导出时值留空。            // CodeFirst 补布尔列时可能以 false 落地（不认 SugarColumn 的 DefaultValue），所以这里分两步：
            //   1) 幂等补列（默认 true，照常导出）；
            //   2) 只在「迁移标记还不存在」时做一次性回填——非敏感列打开、密码/盐值关掉。
            // 标记写在 sys_config（code 列 varchar(20)，所以标记码要短），之后用户在导入配置页手工改的值不会被覆盖。
            try
            {
                using var importFieldDb = ConnInit.GetDbNew();
                EnsureBooleanColumn(importFieldDb, "sys_import_config_field", "exportenabled", true);

                const string maskMigratedCode = "sys.impExpMasked";
                var maskedMigrated = importFieldDb.Ado.SqlQuerySingle<string>(
                    "SELECT \"value\" FROM \"sys_config\" WHERE \"tenantid\" = 'PLATFORM' AND \"code\" = @code AND \"isdeleted\" = false LIMIT 1",
                    new { code = maskMigratedCode }) is not null;

                if (!maskedMigrated)
                {
                    importFieldDb.Ado.ExecuteCommand(
                        "UPDATE \"sys_import_config_field\" SET \"exportenabled\" = (lower(\"column\") NOT IN ('password', 'salt'))");

                    importFieldDb.Ado.ExecuteCommand(
                        "INSERT INTO \"sys_config\" (\"id\", \"code\", \"name\", \"value\", \"orgid\", \"tenantid\", \"isdeleted\", \"isenabled\", \"createdid\", \"createdtime\") " +
                        "VALUES (@id, @code, @name, '1', 0, 'PLATFORM', false, true, 1, now())",
                        new { id = YitIdHelper.NextId(), code = maskMigratedCode, name = "导入导出敏感列脱敏" });
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐导入配置「是否导出数据」列失败");
            }

            // 物料主数据新增「物料等级」列（0 未分级 / 1 A 类 / 2 B 类 / 3 C 类，数字枚举）。
            // InitDB=false 的部署不会走 CodeFirst 补列，缺列时物料列表一 SELECT 就 42703；
            // 存量行落 0（未分级），语义与「老的物料没有分级」一致。
            try
            {
                using var materialDb = ConnInit.GetDbNew();
                EnsureIntColumnBackfilled(materialDb, "plat_material", "grade", 0);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐物料主数据「物料等级」列失败");
            }

            // 物料分类补「备注」列（可空 varchar(200)）。
            // 列表页一直有「备注」列、实体却从来没有这个字段，格子里永远是空的；InitDB=false 的部署
            // 不会走 CodeFirst 补列，缺列时分类列表一 SELECT 就 42703，所以这里单独补一次。
            try
            {
                using var categoryDb = ConnInit.GetDbNew();
                EnsureNullableVarcharColumn(categoryDb, "plat_material_category", "remark", 200);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐物料分类「备注」列失败");
            }

            // 租户新增「所属物料行业」列（可空 varchar(50)，存 PLAT_MATERIAL_INDUSTRY.CODE）。
            // 用途：租户侧使用公共物料信息时按行业做默认过滤。InitDB=false 的部署不会走 CodeFirst 补列，
            // 缺列时租户列表一 SELECT 就 42703（登录时 GetByTenantId 也会读整行）。
            try
            {
                using var tenantIndustryDb = ConnInit.GetDbNew();
                EnsureNullableVarcharColumn(tenantIndustryDb, "sys_tenant", "materialindustrycode", 50);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐租户「所属物料行业」列失败");
            }

            // 网格偏好新增「显示查询行」开关（可空列，老行按默认显示处理）
            try
            {
                using var gridPrefDb = ConnInit.GetDbNew();
                EnsureNullableBooleanColumn(gridPrefDb, "sys_user_grid_pref", "showfilterrow");
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐网格偏好「显示查询行」列失败");
            }

            // 打印模板新增「模板类型」（0 网页打印 / 1 蓝牙打印）：InitDB:false 的存量库不会自动补列，
            // 缺列时模板列表接口一 SELECT 就 42703。打印模板表本身是可选模块（没装打印服务可能根本没这张表），
            // 所以先确认表在再补，避免每次启动都打一条「补列失败」的日志。
            try
            {
                using var printTypeDb = ConnInit.GetDbNew();
                var printTableExists = printTypeDb.Ado.GetInt(
                    "SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'sys_print_template'") > 0;
                if (printTableExists)
                {
                    // 用 Backfilled 版本：列可能被早期手工建过（integer NULL），要一并回填 0 并收紧成 NOT NULL
                    EnsureIntColumnBackfilled(printTypeDb, "sys_print_template", "templatetype", 0);
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐打印模板「模板类型」列失败");
            }

            // 导入配置新增「支持导入 / 支持导出」两个开关（可空列：null = 支持，老配置不用回填），
            // 并给每个租户补一份「操作日志」配置：日志由服务端写入，只能导出、不能导入。
            try
            {
                using var transferDb = ConnInit.GetDbNew();
                EnsureNullableBooleanColumn(transferDb, "sys_import_config", "importenabled");
                EnsureNullableBooleanColumn(transferDb, "sys_import_config", "exportenabled");

                var seeded = EnsureLogExportConfigs(transferDb);
                if (seeded > 0)
                {
                    LogSaveHelper.LogSaveError($"补种「仅导出」的日志类导入配置：{seeded} 个租户", "DBInit");
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐导入配置「支持导入/支持导出」列失败");
            }

            // 操作日志的文本列允许为空（失败原因、请求摘要、操作人等并非每次都有），
            // CodeFirst 首次建表时会把 string? 建成 NOT NULL，这里补一次 DROP NOT NULL（幂等）。
            try
            {
                using var oplogDb = ConnInit.GetDbNew();

                // 「业务模块」是后加的列（前端回传当前菜单名，见 OperationLogFilter.BizModuleHeader）：
                // InitDB:false 的存量库不会走 CodeFirst，不补列一 SELECT 就 42703。
                // 必须先补列再 DROP NOT NULL（列不存在时 ALTER COLUMN 会直接报错）。
                EnsureNullableVarcharColumn(oplogDb, "sys_operation_log", "bizmodule", 100);

                EnsureNullableTextColumns(oplogDb, "sys_operation_log", new[]
                {
                    "module", "bizmodule", "controller", "action", "actionname", "apipath", "httpmethod",
                    "targetid", "operatorcode", "operatorname", "clientip", "errormessage", "requestsummary"
                });

            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐操作日志可空列失败");
            }

            // 软删行也会占用唯一索引：code 唯一索引必须改成“只约束未删除行”的部分唯一索引，
            // 否则删掉一条再新增同编码会直接撞 23505（dup key），而界面上的编码查重又查不到。
            try
            {
                using var indexDb = ConnInit.GetDbNew();
                EnsureSoftDeleteUniqueIndexes(indexDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 增量索引失败（软删唯一索引）");
            }

            // 以下几段都是「种子数据」：菜单权限码、内置应用、字典、内置角色权限、模板租户、导入配置。
            // BaseCore:Schema:Seed=false 时整段跳过——只建表/补列，不往库里写任何业务行。
            if (BaseCoreRuntime.SeedEnabled)
            {
            // 菜单权限码补齐：InitSysData 一旦发现库里有租户就整体跳过，老库永远不会补出“后加的按钮权限”。
            // 这里按权限码幂等补齐（缺就插、软删的复活、父菜单不存在就跳过），升级不需要手工执行 SQL。
            try
            {
                using var menuDb = ConnInit.GetDbNew();
                // 平台「运维管理」分组要先建出来，下面 EnsurePermissionMenus 里的 plat_job:list /
                // plat_job_log:list 才有父页签可挂；同时清掉已下线的「定时任务令牌」页签
                if (menuDb.DbMaintenance.IsAnyTable("PLAT_MENU", false))
                {
                    DBSeedService.EnsurePlatformOpsMenus(menuDb);
                    // 「运维管理」分组建好之后才能挂「文件管理」页签（内部先找 plat_ops）
                    DBSeedService.EnsurePlatformFileMenu(menuDb);
                    // 同理挂「打印模板」页签（与租户侧 /admin/sys/print 同一套后端）
                    DBSeedService.EnsurePlatformPrintTemplateMenu(menuDb);
                    // 「基础数据」9 个页签要在下面 EnsurePermissionMenus 之前建出来：平台段的按钮种子
                    // 是按父页签 Code 挂的，父行不存在就整条跳过——新库首次启动就会一份基础数据按钮都没有。
                    DBSeedService.EnsureBaseDataMenus(menuDb);
                    // 「公共数据」（跨行业物料主数据）一级菜单：物料 / 分类 / 物料属性 / 行业包
                    DBSeedService.EnsurePublicDataMenus(menuDb);
                    // 「应用更新」页签：App 更新包管理与版本检查（/admin/plat/apprelease）
                    DBSeedService.EnsurePlatformAppReleaseMenu(menuDb);
                }

                // 报表管理页签：租户侧挂「系统管理」、平台侧挂「平台管理」。
                // 必须早于下面的 EnsurePermissionMenus —— 两套按钮种子按父页签 Code 挂，父行不存在就整条跳过。
                DBSeedService.EnsureReportMenus(menuDb);

                if (menuDb.DbMaintenance.IsAnyTable("SYS_MENU", false))
                {
                    EnsurePermissionMenus(menuDb);
                }

                // 报表样例数据：装好就能在「报表管理」里点开看效果（幂等，按编码+租户判重）。
                // 租户侧给每个有报表页签的租户 2 数据集 + 3 报表；平台侧 2 数据集（跨租户用户统计）+ 2 报表。
                DBSeedService.EnsureReportSamples(menuDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐菜单权限码失败");
            }

            // 应用配置（SYS_APP）：默认内置一个 local 内部前端应用，供「菜单 · 所属应用」直接可用；
            // 老库升级上来时也要补，否则菜单页的「所属应用」下拉是空的。
            try
            {
                using var appDb = ConnInit.GetDbNew();
                if (appDb.DbMaintenance.IsAnyTable("SYS_APP", false))
                {
                    var seeded = EnsureSysAppSeed(appDb);
                    if (seeded > 0)
                    {
                        LogSaveHelper.LogSysData($"补种默认应用配置（local）{seeded} 条", "DBInit");
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补种默认应用配置失败（SYS_APP）");
            }

            // 种子数据补齐：全部幂等（缺就插、有就跳过），升级老库不需要手工执行 SQL。
            // 顺序有讲究：先给默认租户补字典/内置角色权限，再确保模板租户存在（模板首次创建是从默认租户拷一份基线），
            // 最后再对模板租户补一次字典，覆盖“模板早就建好、后来才加枚举”的情况。
            try
            {
                using var seedDb = ConnInit.GetDbNew();

                if (seedDb.DbMaintenance.IsAnyTable("SYS_PARAM_TYPE", false))
                {
                    // 不只补默认租户：存量租户不会重跑初始化，新加的枚举字典得统一回填一遍
                    DBSeedService.EnsureAllTenantEnumDictionaries(seedDb, 1);
                }

                // 平台「基础数据」9 个页签已在上面的 menuDb 段建好（要早于权限码补齐，否则按钮挂不上父页签），
                // 这里不再重复调用。

                // 业务主数据（基础数据 / 基础建模 / 条码管理）已下线：代码与种子都删了，
                // 但老库里还留着分组/页签/按钮、平台镜像页签和导入配置行，这里每次启动硬删一次（幂等）。
                // 只清菜单/授权/导入配置，BIZ_* 数据表保持原样（历史数据不自动销毁）。
                if (seedDb.DbMaintenance.IsAnyTable("SYS_MENU", false) || seedDb.DbMaintenance.IsAnyTable("PLAT_MENU", false))
                {
                    DBSeedService.RemoveBizMasterData(seedDb);
                }

                // 系统管理下的「导入配置」页签。必须排在下面的 EnsureTenantAdminMenus 之前：
                // 那个方法按「现有菜单」给存量租户超管补授权，晚于它建出来的菜单要等下一次启动才会出现。
                if (seedDb.DbMaintenance.IsAnyTable("SYS_MENU", false))
                {
                    DBSeedService.EnsureImportConfigMenu(seedDb);
                }

                // 组织管理的导入导出配置（字段按实体元数据展开）
                if (seedDb.DbMaintenance.IsAnyTable("SYS_IMPORT_CONFIG", false))
                {
                    DBSeedService.EnsureOrgImportConfig(seedDb);
                }

                // 消息中心：租户/平台菜单 + 内置模板 + 渠道默认行（幂等）。
                // 必须排在下面的 EnsureTenantAdminMenus 之前：那个方法按「现有菜单」给存量租户超管补授权。
                if (seedDb.DbMaintenance.IsAnyTable("SYS_MENU", false))
                {
                    DBSeedService.EnsureMessageCenterMenus(seedDb);
                }

                if (seedDb.DbMaintenance.IsAnyTable("PLAT_MENU", false))
                {
                    DBSeedService.EnsurePlatformMessageCenterMenus(seedDb);

                    // 平台顶层导航顺序统一校正（消息中心提为顶级、基础数据压到最末）：
                    // 建菜单的种子只在校验「新建行」时用 OrderNo，老库那几行不会跟着变，所以每次启动纠一次。
                    DBSeedService.EnsurePlatformTopMenuOrder(seedDb);

                    // 平台页签图标补齐（老库 6 个页签当初种子就没写 Icon，导航只剩文字）。
                    DBSeedService.EnsurePlatformMenuIcons(seedDb);
                }

                // 中医药行业物料公共数据：行业包 / 分类树 / 属性定义 / 503 味中药材（见 DBSeedService.TcmMaterials）。
                // 只补缺、不覆盖已有行——用户在「公共数据」页签里改过的数据不会被下一次启动改回草稿值。
                try
                {
                    DBSeedService.EnsureTcmMaterialSeeds(seedDb);
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "[降级] 补种中医药公共物料失败");
                }

                // 内置角色的授权种子要排在「所有菜单/按钮都建出来」之后：
                //  · 平台角色（审计员 / 运营人员）：菜单编码清单里含「基础数据」9 个页签与消息中心，
                //    早于 EnsureBaseDataMenus / EnsurePlatformMessageCenterMenus 跑就会一半挂不上（授权弹窗勾不到）；
                //  · 租户内置访客（普通用户）：按“现有菜单”授只读，晚一点才能把导入配置、消息中心这些后加页签带上。
                if (seedDb.DbMaintenance.IsAnyTable("PLAT_ROLE_PERMISSION", false))
                {
                    DBSeedService.EnsurePlatformRolePermissions(seedDb);
                }

                if (seedDb.DbMaintenance.IsAnyTable("SYS_ROLE_PERMISSION", false))
                {
                    DBSeedService.EnsureAllTenantGuestPermissions(seedDb, 1);
                }

                if (seedDb.DbMaintenance.IsAnyTable("SYS_MESSAGE_TEMPLATE", false))
                {
                    DBSeedService.EnsureMessageTemplates(seedDb);
                }

                if (seedDb.DbMaintenance.IsAnyTable("SYS_MESSAGE_CHANNEL", false))
                {
                    DBSeedService.EnsureMessageChannels(seedDb);
                }

                // 平台用户默认订阅「新增租户待审核」：让审核提醒开箱可用（用户可在消息订阅页改渠道/停用）
                if (seedDb.DbMaintenance.IsAnyTable("SYS_MESSAGE_SUBSCRIPTION", false))
                {
                    DBSeedService.EnsurePlatformAuditSubscriptions(seedDb);
                }

                if (seedDb.DbMaintenance.IsAnyTable("SYS_TENANT", false))
                {
                    TenantInitService.EnsureTemplateTenant(seedDb);

                    // 接口令牌编码的流水号规则（每个租户一条，缺就补；见 DBSeedService.EnsureApiTokenNumberRule）
                    DBSeedService.EnsureApiTokenNumberRule(seedDb);

                    // 数据库连接默认行（local 本机库）：平台 / 模板 / 默认租户 / 所有存量租户各一条
                    DBSeedService.EnsureDbConnectionSeeds(seedDb);

                    // 打印服务的分页测试模板（明细固定 75 行 > 单页容量）：人工验证「打印存 PDF 是否分页」用，
                    // 幂等按「租户 + 编码」，删了下次启动会补回来。见 DBSeedService.Print.cs
                    if (seedDb.DbMaintenance.IsAnyTable("SYS_PRINT_TEMPLATE", false))
                    {
                        DBSeedService.EnsurePrintPagingDemoTemplate(seedDb);
                    }

                    // 模板租户的租户配置出厂值：新租户初始化时由 CopyConfigs 整份拷过去（见 DBSeedService.EnsureTemplateConfigs）
                    if (seedDb.DbMaintenance.IsAnyTable("SYS_CONFIG", false))
                    {
                        DBSeedService.EnsureTemplateConfigs(seedDb);

                        // 平台默认的日志保留天数（SYS_CONFIG 平台行）：租户没单独配置时清理任务读它
                        DBSeedService.EnsurePlatformLogRetentionConfig(seedDb);
                    }

                    if (seedDb.DbMaintenance.IsAnyTable("SYS_PARAM_TYPE", false))
                    {
                        DBSeedService.EnsureEnumDictionaries(seedDb, TenantInitService.TemplateTenantCode, 1);
                    }

                    // 「基础数据 · 租户角色」页维护的是模板租户的角色：模板里得先有一个可拷贝的角色基线
                    if (seedDb.DbMaintenance.IsAnyTable("SYS_ROLE", false))
                    {
                        TenantInitService.EnsureTemplateRoles(seedDb);

                        // 存量租户的超管角色：补齐后来新增的菜单授权（例如「租户配置」），否则菜单行补了也进不了左导航
                        if (seedDb.DbMaintenance.IsAnyTable("SYS_ROLE_PERMISSION", false)
                            && seedDb.DbMaintenance.IsAnyTable("SYS_TENANT", false))
                        {
                            TenantInitService.EnsureTenantAdminMenus(seedDb);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 补齐种子数据失败（数据字典/内置角色权限/基础数据模板租户）");
            }
            }

            // 品牌配置从 SYS_PLAT_CONFIG / SYS_CONFIG 的 ui.* 键值行迁到独立表 SYS_BRANDING，
            // 迁移只跑一次（表里已有数据就直接跳过），迁完顺手删掉旧键值行，避免两处数据源互相打架。
            try
            {
                using var brandDb = ConnInit.GetDbNew();
                MigrateBranding(brandDb);
                // 「默认打开菜单页签」是 SYS_BRANDING 后加的列：InitDB=false 的部署不走 CodeFirst.InitTables，
                // 不显式补列，运行期读品牌就会 42703（column homepath does not exist）
                EnsureNullableVarcharColumn(brandDb, "sys_branding", "homepath", 300);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 品牌配置迁移失败（SYS_BRANDING）");
            }
            // 收尾补齐（幂等）：模板租户是在上面那批菜单种子之后才建出来的，所以「按租户补齐菜单」的
            // 那几个种子在空库首启时还轮不到模板租户（也连带漏掉一部分依赖它的按钮），要等第二次启动才补齐。
            // 这里在全部租户都建好之后再跑一遍 —— 它们都是按 (TenantId, Code) 判重的，重复执行只补缺失行。
            if (BaseCoreRuntime.SeedEnabled)
            {
                try
                {
                    using var lateSeedDb = ConnInit.GetDbNew();
                    if (lateSeedDb.DbMaintenance.IsAnyTable("SYS_MENU", false))
                    {
                        DBSeedService.EnsureImportConfigMenu(lateSeedDb);
                        DBSeedService.EnsureMessageCenterMenus(lateSeedDb);

                        if (lateSeedDb.DbMaintenance.IsAnyTable("PLAT_MENU", false))
                        {
                            DBSeedService.EnsurePlatformFileMenu(lateSeedDb);
                            // 晚建出来的 PLAT_MENU 同样要补「打印模板」页签
                            DBSeedService.EnsurePlatformPrintTemplateMenu(lateSeedDb);
                            DBSeedService.EnsureBaseDataMenus(lateSeedDb);
                            DBSeedService.EnsurePlatformMessageCenterMenus(lateSeedDb);
                            // 老库里 PLAT_MENU 晚建出来的场景也要补「应用更新」页签
                            DBSeedService.EnsurePlatformAppReleaseMenu(lateSeedDb);
                            // 晚建出来的平台页签同样补图标（与上面首轮调用同一口径，幂等）
                            DBSeedService.EnsurePlatformMenuIcons(lateSeedDb);
                        }

                        EnsurePermissionMenus(lateSeedDb);

                        // 角色授权也要在「按钮全部建出来」之后再补一次：上面的授权种子按「现有菜单」授，
                        // 晚建出来的那一批按钮（导入配置 / 消息中心 / 基础数据）否则要等第二次启动才进得了角色。
                        if (lateSeedDb.DbMaintenance.IsAnyTable("PLAT_ROLE_PERMISSION", false))
                        {
                            DBSeedService.EnsurePlatformRolePermissions(lateSeedDb);
                        }

                        if (lateSeedDb.DbMaintenance.IsAnyTable("SYS_ROLE_PERMISSION", false))
                        {
                            DBSeedService.EnsureAllTenantGuestPermissions(lateSeedDb, 1);
                            TenantInitService.EnsureTenantAdminMenus(lateSeedDb);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "[降级] 收尾补齐菜单种子失败");
                }
            }

            // 品牌配置出厂值：SYS_BRANDING 空表时补上平台 / 默认租户 / 模板租户三行。
            // 老库当年是从 PLAT_CONFIG / SYS_CONFIG 的 ui.* 键值行迁过来的（MigrateBranding），
            // 新库没有那些旧行，不补就是空表 —— 平台配置页打开一片空白，界面只能落到代码里的兜底值。
            try
            {
                using var brandSeedDb = ConnInit.GetDbNew();
                EnsureBrandingSeeds(brandSeedDb);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 写入品牌配置出厂值失败（SYS_BRANDING）");
            }

            // 平台菜单按编码去重：空库首次启动时「运维管理」等分组会被建两次 ——
            // DBSeedService.EnsurePlatformOpsMenus 先按编码建一批，随后 InitSysData 里的历史硬编码 Id 种子
            // （InitPlatMenu）又盲插一份，同一个 code 在 PLATFORM 下就有两行：导航重复、
            // 角色授权弹窗勾了一处另一处不生效、按钮显隐按错行判断。这里幂等合并
            // （子行改挂 + 角色授权改挂 + 多余行软删），老库也会在下次启动自动收敛。
            try
            {
                using var dedupeDb = ConnInit.GetDbNew();
                if (dedupeDb.DbMaintenance.IsAnyTable("PLAT_MENU", false))
                {
                    MergeDuplicatePlatformMenus(dedupeDb);
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 合并重复平台菜单失败");
            }

            // 演示账号：独立开关（Security:InitDemoAccounts），与建表/种子数据解耦，
            // 便于在已有数据的库上单独补齐账号；默认关闭，生产环境请勿开启。
            // 必须排在「全量建表 + 内置种子」之后：空库首启时 SYS_TENANT / SYS_ROLE 还不存在，
            // 放在前面会整段失败（以前就是先失败、要等第二次启动才种出 tenantadmin/platadmin）。
            if (AppSettingsConfigHelper.InitDemoAccounts)
            {
                try
                {
                    using var demoDb = ConnInit.GetDbNew();
                    // 启动期必须同步：这里是宿主启动流程（没有 async 上下文），失败只降级记日志
                    InitDemoAccounts(demoDb).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "[降级] 初始化演示账号失败");
                }
            }
        }

        /// <summary>
        /// 初始化表数据，可以在这里创建系统数据库或者执行一些系统级别的初始化操作，例如创建默认的管理员账号、初始化权限数据等
        /// </summary>
        public static async Task InitSysData(ISqlSugarClient db)
        {
            // 幂等保护：种子数据一旦存在就直接跳过。
            // 原实现没有任何存在性检查，AInitDB.txt 丢失、换机器部署或换库后都会重复插入租户/菜单/权限，产生脏数据。
            if (await db.Queryable<SysTenant>().AnyAsync())
            {
                LogSaveHelper.LogSysData("检测到数据库已有基础数据，跳过种子数据初始化", "DBInit");

                return;
            }

            // 租户
            await db.Insertable(InitTenant()).ExecuteCommandAsync();

            // 组织
            await db.Insertable(InitSysOrg()).ExecuteCommandAsync();

            // 角色
            await db.Insertable(InitSysRole()).ExecuteCommandAsync();

            // 管理员用户
            await db.Insertable(InitAdminUser()).ExecuteCommandAsync();

            // 用户角色关联
            await db.Insertable(InitAdminUserRole()).ExecuteCommandAsync();

            // 流水号规则
            await db.Insertable(InitSysNumberRule()).ExecuteCommandAsync();

            // 菜单
            await db.Insertable(InitSysMenu()).ExecuteCommandAsync();

            // 菜单显示项
            await db.Insertable(InitSysMenuConfig()).ExecuteCommandAsync();

            // 平台角色
            await db.Insertable(InitPlatRole()).ExecuteCommandAsync();

            // 平台菜单
            await db.Insertable(InitPlatMenu()).ExecuteCommandAsync();

            // 平台角色-菜单权限
            await db.Insertable(InitPlatRolePermission()).ExecuteCommandAsync();

            // 平台角色-用户关联
            await db.Insertable(InitPlatRoleUser()).ExecuteCommandAsync();

        }

        /// <summary>
        /// 报表布局收敛前，把即将删除的报表（<c>layoutmode IN (1,3)</c>）整行导成 JSON 文件留档。
        /// 返回文件路径；没有数据或写不成功返回 <c>null</c>。
        /// </summary>
        /// <remarks>
        /// <para>为什么必须有：这是本仓第一次「破坏性迁移」（硬删报表并级联删分享/收藏/订阅），
        /// 只靠 <c>SYS_CONFIG</c> 标记保证只跑一次，删完库里就没有原始内容了。</para>
        /// <para>只在 PostgreSQL 上做——用 <c>json_agg</c> 让库直接把整行拼成 JSON，避免再手写一套行映射；
        /// 其它方言跳过归档（删除计数照常记日志）。归档目录：<c>程序目录/Data/report-archive/</c>。</para>
        /// </remarks>
        private static string? ArchiveDoomedReports(ISqlSugarClient db)
        {
            try
            {
                if (db.CurrentConnectionConfig.DbType != DbType.PostgreSQL)
                {
                    return null;
                }

                var json = db.Ado.GetString(
                    "SELECT json_agg(t)::text FROM (SELECT * FROM sys_report WHERE layoutmode IN (1, 3)) AS t");
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                var folder = Path.Combine(AppContext.BaseDirectory, "Data", "report-archive");
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, $"report-layout-{DateTime.Now:yyyyMMddHHmmss}.json");
                File.WriteAllText(file, json);
                return file;
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 归档旧布局报表失败（继续执行删除）");
                return null;
            }
        }

        #region 初始化数据-避免使用脚本，切换数据库就GG

        private static string DefOrg = DBConfigHelper.DefaultCode;

        /// <summary>
        /// 初始化租户数据，可以在这里创建默认的租户信息，例如租户名称、租户编码、租户管理员账号等
        /// </summary>
        /// <returns></returns>
        public static SysTenant InitTenant()
        {
            var sysTenant = new SysTenant
            {
                Id = 1,
                Code = DefOrg,
                Name = "默认租户",
                RegionCode = "513134",
                AddRess = "广东省",
                DbConnectionString = string.Empty,
                DbType = DBConnType.PostgreSQL,
                CreatedId = 1,
                OrgId = 0,
                TenantId = DefOrg,
                Remark = "默认租户",
                Status = SysTenantEnum.Enabled,
            };

            return sysTenant;
        }

        /// <summary>
        /// 初始化组织数据
        /// </summary>
        /// <returns></returns>
        public static SysOrg InitSysOrg()
        {
            var sysOrg = new SysOrg
            {
                Id = 1,
                Code = DefOrg,
                Name = "默认家庭",
                CreatedId = 1,
                TenantId = DefOrg,
                OrgLevel = 1,
                OrgPath = $"/{DefOrg}",
                Description = "默认家庭"
            };
            return sysOrg;
        }

        public static List<SysRole> InitSysRole()
        {
            var results = new List<SysRole>();

            var sysRole = new SysRole
            {
                Id = 1,
                Name = "管理员",
                IsSys = true,
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                IsSuperAdmin = true,
            };
            results.Add(sysRole);

            var sysRole1 = new SysRole
            {
                Id = 2,
                Name = "普通用户",
                IsSys = true,
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
            };
            results.Add(sysRole1);

            return results;

        }

        /// <summary>
        /// 初始化系统角色
        /// </summary>
        /// <returns></returns>
        public static List<SysUser> InitAdminUser()
        {
            var result = new List<SysUser>();

            var passWord = PasswordHelper.HashPassword(ResolveInitAdminPassword());

            var sysUser = new SysUser
            {
                Id = 1,
                UserCode = "admin",
                UserName = "超级管理员",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                Password = passWord,
                NickName = "超级管理员",
                Status = SysUserEnum.Normal,
                UserType = SysUserTypeEnum.SuperAdmin,
            };
            result.Add(sysUser);

            var guestUser = new SysUser
            {
                Id = 2,
                UserCode = "guest",
                UserName = "guest",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                Password = passWord,
                NickName = "游客",
                Status = SysUserEnum.Normal,
            };
            result.Add(guestUser);

            return result;
        }

        /// <summary>
        /// 解析内置账号（admin/guest）的初始密码。
        /// 优先读取配置 Security:InitAdminPassword；未配置时随机生成 16 位密码并写入日志文件，
        /// 不再使用 “123456” 这类出厂口令，避免初始化后即可被默认凭据登录。
        /// </summary>
        private static string ResolveInitAdminPassword()
        {
            var configuredPassword = AppSettingsConfigHelper.InitAdminPassword;
            if (!string.IsNullOrWhiteSpace(configuredPassword))
            {
                return configuredPassword.Trim();
            }

            var randomPassword = Guid.NewGuid().ToString("N")[..16];

            LogSaveHelper.LogSysData(
                "内置账号初始密码（随机生成）",
                $"DBInit.InitAdminUser{Environment.NewLine}admin/guest 初始密码：{randomPassword}{Environment.NewLine}请登录后立即修改；生产环境请通过 Security:InitAdminPassword 显式配置。");

            return randomPassword;
        }

        public static List<SysRoleUser> InitAdminUserRole()
        {
            var result = new List<SysRoleUser>();
            var sysUserRole = new SysRoleUser
            {
                Id = 1,
                UserId = 1,
                RoleId = 1,
                CreatedId = 1,
                TenantId = "",
                OrgId = 1,
            };
            result.Add(sysUserRole);
            var guestUserRole = new SysRoleUser
            {
                Id = 2,
                UserId = 2,
                RoleId = 2,
                CreatedId = 1,
                TenantId = "",
                OrgId = 1,
            };
            result.Add(guestUserRole);
            return result;
        }

        /// <summary>
        /// 初始化流水号规则数据
        /// </summary>
        public static SysNumberRule InitSysNumberRule()
        {
            var rule = new SysNumberRule
            {
                Id = 1,
                Code = "LG",
                Name = "用户编号",
                Prefix = "LG",
                Suffix = "",
                DateFormat = "yyyyMMdd",
                SequenceDigit = 6,
                ResetType = ResetTypeEnum.Daily,
                Description = "登录用户编号生成规则",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
            };

            return rule;
        }

        /// <summary>
        /// 初始化菜单数据
        /// </summary>
        public static List<SysMenu> InitSysMenu()
        {
            var menus = new List<SysMenu>();

            // ===== 系统管理（菜单） =====
            var sysMenu = new SysMenu
            {
                Id = 1,
                MstId = 0,
                Code = "sys",
                Name = "系统管理",
                Icon = "fa-solid fa-gear",
                Type = SysMenuEnum.Menu,
                Path = "/sys",
                Description = "系统管理",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 1,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            };
            menus.Add(sysMenu);

            // ===== 用户管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 2,
                MstId = 1,
                Code = "sys_user",
                Name = "用户管理",
                Icon = "fa-solid fa-user",
                Type = SysMenuEnum.Tab,
                Path = "/sys/user",
                Description = "管理系统用户",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 1,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // 用户管理 - 按钮
            menus.AddRange(CreateButtons(2, "sys_user", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 角色管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 7,
                MstId = 1,
                Code = "sys_role",
                Name = "角色管理",
                Icon = "fa-solid fa-users",
                Type = SysMenuEnum.Tab,
                Path = "/sys/role",
                Description = "管理系统角色与权限",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 2,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.AddRange(CreateButtons(7, "sys_role", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 菜单管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 12,
                MstId = 1,
                Code = "sys_menu",
                Name = "菜单管理",
                Icon = "fa-solid fa-sitemap",
                Type = SysMenuEnum.Tab,
                Path = "/sys/menu",
                Description = "管理系统菜单与配置",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.AddRange(CreateButtons(12, "sys_menu", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 首页（页签） =====
            menus.Add(new SysMenu
            {
                Id = 17,
                MstId = 0,
                Code = "home",
                Name = "首页",
                Icon = "fa-solid fa-house",
                Type = SysMenuEnum.Tab,
                Path = "/home",
                Description = "系统首页仪表盘",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 0,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 组织管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 18,
                MstId = 1,
                Code = "sys_org",
                Name = "组织管理",
                Icon = "fa-solid fa-building",
                Type = SysMenuEnum.Tab,
                Path = "/sys/org",
                Description = "管理组织架构",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 4,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(18, "sys_org", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 租户管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 19,
                MstId = 1,
                Code = "sys_tenant",
                Name = "租户管理",
                Icon = "fa-solid fa-hotel",
                Type = SysMenuEnum.Tab,
                Path = "/sys/tenant",
                Description = "管理多租户",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(19, "sys_tenant", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 系统配置（页签） =====
            menus.Add(new SysMenu
            {
                Id = 30,
                MstId = 1,
                Code = "sys_config",
                Name = "系统配置",
                Icon = "fa-solid fa-sliders",
                Type = SysMenuEnum.Tab,
                Path = "/sys/config",
                Description = "管理系统配置参数",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 6,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(30, "sys_config", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 租户配置（页签） =====
            // 页面是租户自己维护品牌/登录/租户参数（TenantConfig.razor），入口必须出现在导航里。
            // 按钮不在这里种：本页签是后来补的，老库靠 SystemPermissionSeeds 里的
            // sys_tenant_config_list / sys_tenant_config_upd 幂等补齐（新建库同样走那份种子）。
            menus.Add(new SysMenu
            {
                // 35 是空闲编号（34 已被下面的「文件管理」占用，别重号：首初始化会撞主键）
                Id = 35,
                MstId = 1,
                Code = "sys_tenant_config",
                Name = "租户配置",
                Icon = "fa-solid fa-palette",
                Type = SysMenuEnum.Tab,
                Path = "/sys/tenant-config",
                Description = "配置当前租户的品牌、登录与租户参数",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 6.5m,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 数据字典（页签） =====
            menus.Add(new SysMenu
            {
                Id = 31,
                MstId = 1,
                Code = "sys_param",
                Name = "数据字典",
                Icon = "fa-solid fa-book",
                Type = SysMenuEnum.Tab,
                Path = "/sys/param",
                Description = "管理系统数据字典",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 7,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(31, "sys_param", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 流水号规则（页签） =====
            menus.Add(new SysMenu
            {
                Id = 32,
                MstId = 1,
                Code = "sys_number_rule",
                Name = "流水号规则",
                Icon = "fa-solid fa-list-ol",
                Type = SysMenuEnum.Tab,
                Path = "/sys/number-rule",
                Description = "管理流水号生成规则",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 8,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(32, "sys_number_rule", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 流水号生成日志（页签） =====
            // 「生成」动作每次都会写一行 SYS_NUMBER_LOG（规则Code / 起止号码 / 数量 / 操作人 / 时间），
            // 这里给租户管理端补一个只读入口，出问题能自查「谁在什么时候取走了哪些号」。
            // 归属「日志管理」分组（id=36），和操作日志、令牌日志是同一类东西，别再塞进「系统管理」。
            menus.Add(new SysMenu
            {
                Id = 37,
                MstId = 36,
                Code = "sys_number_log",
                Name = "流水号日志",
                Icon = "fa-solid fa-clock-rotate-left",
                Type = SysMenuEnum.Tab,
                Path = "/sys/number-log",
                Description = "查看流水号生成日志",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.AddRange(CreateButtons(37, "sys_number_log", new[] { "查询", "删除" }));

            // ===== 操作日志（页签） =====
            // 租户管理端的重要写操作（模块 / 接口 / 动作 / 操作人 / 操作时间）都记录在这里；
            // 页面只读，按钮只有「查询」「删除」（清理历史）。
            menus.Add(new SysMenu
            {
                Id = 33,
                MstId = 1,
                Code = "sys_operation_log",
                Name = "操作日志",
                Icon = "fa-solid fa-clipboard-list",
                Type = SysMenuEnum.Tab,
                Path = "/sys/operation-log",
                Description = "查看租户管理端的操作日志",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 9,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // 按钮编号与权限码都按控制器口径 sys_operation_log:*（SYS_MENU.Code 已加宽到 varchar(50)）
            menus.AddRange(CreateButtons(33, "sys_operation_log", new[] { "查询", "删除" }));

            // ===== 运维管理（菜单） =====
            // 定时任务 / 在线用户 / 打印模板是运维视角的页面，单独一个分组；
            // 任务执行日志按用户要求归到「日志管理」（id=36）下，不再出现在这里。
            // 真正的调度在独立宿主 BaseCore.JobHost（同库直连，也可 JobHost:AutoStart 随本宿主启动）。
            menus.Add(new SysMenu
            {
                Id = 39,
                MstId = 0,
                Code = "sys_ops",
                Name = "运维管理",
                Icon = "fa-solid fa-screwdriver-wrench",
                Type = SysMenuEnum.Menu,
                Path = "/ops",
                Description = "定时任务、在线用户与打印模板",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 定时任务（页签） =====
            // 只维护「什么时候、以什么方式、调哪个接口」的配置。
            // 按钮不在这里种：启停用的 SetStatus 不是标准动词，统一由 SystemPermissionSeeds 显式给码
            // （sys_job_list / add / upd / del / setstatus），CreateButtons 拼不出 setstatus。
            // 页面走后台内置网格 /admin/sys/job（Path 是站内路由，AppCode 为空）：
            // 网格里的「立即执行 / 启用停用」调 BaseCore 的 /api/UiJobRuntime/*，
            // 由后端转调定时任务服务（BaseCore.JobHost）的 /api/jobs/run|toggle，失败回落写库。
            // 这样新建人/修改人由底座统一回填，任务本身也不必先到外部界面才看得到。
            menus.Add(new SysMenu
            {
                Id = 38,
                MstId = 39,
                Code = "sys_job",
                Name = "定时任务",
                Icon = "fa-solid fa-clock",
                Type = SysMenuEnum.Tab,
                Path = "/sys/job",
                AppCode = null,
                Description = "维护接口级定时任务（Cron + 请求地址 + 参数 + 授权）",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 1,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.Add(new SysMenu
            {
                Id = 40,
                MstId = 36,
                Code = "sys_job_log",
                Name = "任务执行日志",
                Icon = "fa-solid fa-list-check",
                Type = SysMenuEnum.Tab,
                Path = "/sys/job-log",
                Description = "查看定时任务每次执行的结果",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(40, "sys_job_log", new[] { "查询" }));

            menus.Add(new SysMenu
            {
                Id = 41,
                MstId = 39,
                Code = "sys_online",
                Name = "在线用户",
                Icon = "fa-solid fa-signal",
                Type = SysMenuEnum.Tab,
                Path = "/sys/online",
                Description = "当前在线的用户与会话",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 打印模板（页签） =====
            // 网格维护模板元数据（编码/名称/分类/参数定义）；正文 .rtpf 在打印服务的网页设计器里编辑，
            // 操作列「设计」按票据跳到 BaseCore.PrintHost 的独立设计界面（不显示退出登录等后台操作）。
            menus.Add(new SysMenu
            {
                Id = 43,
                MstId = 39,
                Code = "sys_print_template",
                Name = "打印模板",
                Icon = "fa-solid fa-file-lines",
                Type = SysMenuEnum.Tab,
                Path = "/sys/print",
                Description = "打印模板管理（.rtpf 正文在打印服务的网页设计器里编辑）",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(43, "sys_print_template", new[] { "查询", "新增", "修改", "删除" }));
            // ===== 打印日志（页签） =====
            // 打印服务（BaseCore.PrintHost）自己维护模板与设计器，后台只管日志，
            // 所以这里挂在「日志管理」（id=36）下，不再出现在「运维管理」里。
            menus.Add(new SysMenu
            {
                Id = 44,
                MstId = 36,
                Code = "sys_print_log",
                Name = "打印日志",
                Icon = "fa-solid fa-clock-rotate-left",
                Type = SysMenuEnum.Tab,
                Path = "/sys/print-log",
                Description = "打印任务的调用、认领、打印与取消记录",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 4,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(44, "print_log", new[] { "查询" }));
            // ===== 文件管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 34,
                MstId = 0,
                Code = "file",
                Name = "文件管理",
                Icon = "fa-solid fa-folder",
                Type = SysMenuEnum.Menu,
                Path = "/file",
                Description = "管理文件存储",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 日志管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 36,
                MstId = 0,
                Code = "log",
                Name = "日志管理",
                Icon = "fa-solid fa-clipboard-list",
                Type = SysMenuEnum.Menu,
                Path = "/log",
                Description = "查看系统日志",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 4,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            return menus;
        }

        /// <summary>
        /// 补建租户管理端「应用配置」页签（老库升级用：InitSysMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 页面路由 <c>/admin/sys/app</c>（<c>App.razor</c>）。
        /// 按钮（查询/新增/修改/删除）由 <c>SystemPermissionSeeds</c> 里的 sys_app_list/add/upd/del 统一补齐。
        /// </remarks>
        private static int EnsureSysAppMenu(ISqlSugarClient db, List<SysMenu> menus)
        {
            var parents = menus
                .Where(x => !x.IsDeleted && string.Equals(x.Code, "sys", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (parents.Count == 0)
            {
                return 0;
            }

            var added = 0;
            var nextId = GetNextMenuId(db, "sys_menu");
            foreach (var parent in parents)
            {
                var tenantId = parent.TenantId ?? string.Empty;
                var existed = menus.FirstOrDefault(x => !x.IsDeleted
                                                         && string.Equals(x.Code, "sys_app", StringComparison.OrdinalIgnoreCase)
                                                         && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                // 排在「操作日志」后面；该位置被同级页签占了就退回「同级最大 + 1」，避免两个页签同序导致展示顺序不稳定
                var siblings = menus.Where(x => x.MstId == parent.Id).ToList();
                var logOrder = siblings
                    .Where(x => string.Equals(x.Code, "sys_operation_log", StringComparison.OrdinalIgnoreCase))
                    .Select(x => (decimal?)x.OrderNo)
                    .FirstOrDefault();
                var maxOrder = siblings.Where(x => x.Id != existed?.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max();
                var preferred = logOrder.HasValue ? logOrder.Value + 1 : maxOrder + 1;
                var orderTaken = siblings.Any(x => x.Id != existed?.Id && x.OrderNo == preferred);
                var orderNo = orderTaken ? maxOrder + 1 : preferred;

                if (existed is not null)
                {
                    // 老库早期补种可能已经撞号：发现就挪到末尾，挪过的不再重复
                    if (existed.OrderNo != orderNo && siblings.Any(x => x.Id != existed.Id && x.OrderNo == existed.OrderNo))
                    {
                        db.Updateable<SysMenu>()
                          .SetColumns(x => new SysMenu { OrderNo = orderNo })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                    }

                    continue;
                }

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = "sys_app",
                    Name = "应用配置",
                    Icon = "fa-solid fa-layer-group",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/app",
                    Description = "管理内部/外部前端服务，菜单页签可指定所属应用",
                    IsVisible = true,
                    IsEnabled = true,
                    IsCustom = false,
                    OrderNo = orderNo,
                    CreatedId = 1,
                    TenantId = parent.TenantId,
                    OrgId = 0,
                };

                db.Insertable(row).ExecuteCommand();
                menus.Add(row);
                added++;
            }

            return added;
        }

        /// <summary>
        /// 租户管理端「接口令牌」页签的显示名。
        /// </summary>
        /// <remarks>
        /// 原名「外部接口访问授权」太长（同级页签都是「用户管理 / 应用配置」这类 4 字），
        /// 菜单里挤、页签上也占宽；功能没变，只是名字缩短，权限码 <c>sys_api_token</c> 不动。
        /// </remarks>
        private const string ApiTokenMenuName = "接口令牌";

        /// <summary>
        /// 补建租户管理端「接口令牌」页签（老库升级用）。
        /// </summary>
        /// <remarks>
        /// 页面路由 <c>/admin/sys/api-token</c>（<c>ApiToken.razor</c>）。
        /// 按钮（查询/申请/修改/删除/重新生成）由 <c>SystemPermissionSeeds</c> 里的 sys_api_token_* 统一补齐。
        /// </remarks>
        private static int EnsureSysApiTokenMenu(ISqlSugarClient db, List<SysMenu> menus)
        {
            var parents = menus
                .Where(x => !x.IsDeleted && string.Equals(x.Code, "sys", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (parents.Count == 0)
            {
                return 0;
            }

            var added = 0;
            var nextId = GetNextMenuId(db, "sys_menu");
            foreach (var parent in parents)
            {
                var tenantId = parent.TenantId ?? string.Empty;
                var existed = menus.FirstOrDefault(x => !x.IsDeleted
                                                         && string.Equals(x.Code, "sys_api_token", StringComparison.OrdinalIgnoreCase)
                                                         && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                // 排在「应用配置」后面；该位置被同级页签占了就退回「同级最大 + 1」
                var siblings = menus.Where(x => x.MstId == parent.Id).ToList();
                var appOrder = siblings
                    .Where(x => string.Equals(x.Code, "sys_app", StringComparison.OrdinalIgnoreCase))
                    .Select(x => (decimal?)x.OrderNo)
                    .FirstOrDefault();
                var maxOrder = siblings.Where(x => x.Id != existed?.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max();
                var preferred = appOrder.HasValue ? appOrder.Value + 1 : maxOrder + 1;
                var orderTaken = siblings.Any(x => x.Id != existed?.Id && x.OrderNo == preferred);
                var orderNo = orderTaken ? maxOrder + 1 : preferred;

                if (existed is not null)
                {
                    // 老库里的页签名是「外部接口访问授权」（8 个字，和同级页签的 4 字风格不齐、菜单里也挤），
                    // 统一改成「接口令牌」；用户自己改过的名字不覆盖（只改这一条种下来的页签行）。
                    if (!string.Equals(existed.Name, ApiTokenMenuName, StringComparison.Ordinal))
                    {
                        db.Updateable<SysMenu>()
                          .SetColumns(x => new SysMenu { Name = ApiTokenMenuName })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                        existed.Name = ApiTokenMenuName;
                    }

                    if (existed.OrderNo != orderNo && siblings.Any(x => x.Id != existed.Id && x.OrderNo == existed.OrderNo))
                    {
                        db.Updateable<SysMenu>()
                          .SetColumns(x => new SysMenu { OrderNo = orderNo })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                    }

                    continue;
                }

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = "sys_api_token",
                    Name = ApiTokenMenuName,
                    Icon = "fa-solid fa-key",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/api-token",
                    Description = "为外部系统签发接口令牌，按授权范围开放本系统接口",
                    IsVisible = true,
                    IsEnabled = true,
                    IsCustom = false,
                    OrderNo = orderNo,
                    CreatedId = 1,
                    TenantId = parent.TenantId,
                    OrgId = 0,
                };

                db.Insertable(row).ExecuteCommand();
                menus.Add(row);
                added++;
            }

            return added;
        }

        /// <summary>
        /// 把租户「日志管理」整理成分组：下面是「操作日志」和「令牌日志」两个页签（老库升级用）。
        /// </summary>
        /// <remarks>
        /// 改造前：顶层「日志管理」（Code=log、Path=/log）直接就是令牌访问日志页，
        /// 而「操作日志」却挂在「系统管理」里，同一类东西散在两处。
        /// 改造后：顶层「日志管理」只当分组，两个页签分别指 /sys/operation-log 与 /log；
        /// 令牌日志页签的按钮（api_access_log:list/del）从分组挪到页签下面，权限码与角色授权保持不变。
        /// </remarks>
        private static int EnsureSysLogGroupMenu(ISqlSugarClient db, List<SysMenu> menus)
        {
            var groups = menus
                .Where(x => !x.IsDeleted
                            && x.MstId == 0
                            && string.Equals(x.Code, "log", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (groups.Count == 0)
            {
                return 0;
            }

            var added = 0;
            var nextId = GetNextMenuId(db, "sys_menu");
            foreach (var group in groups)
            {
                var tenantId = group.TenantId ?? string.Empty;

                // 「操作日志」从「系统管理」搬到分组下面（老库首次升级会真的换父级）
                var operation = menus.FirstOrDefault(x => !x.IsDeleted
                                                          && string.Equals(x.Code, "sys_operation_log", StringComparison.OrdinalIgnoreCase)
                                                          && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (operation is not null && (operation.MstId != group.Id || operation.OrderNo != 1m))
                {
                    db.Updateable<SysMenu>()
                      .SetColumns(x => new SysMenu { MstId = group.Id, OrderNo = 1m })
                      .Where(x => x.Id == operation.Id)
                      .ExecuteCommand();
                    operation.MstId = group.Id;
                    operation.OrderNo = 1m;
                }

                // 「令牌日志」页签：指的就是原来的 /log 页面
                var tokenLog = menus.FirstOrDefault(x => !x.IsDeleted
                                                          && string.Equals(x.Code, "sys_api_log", StringComparison.OrdinalIgnoreCase)
                                                          && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (tokenLog is null)
                {
                    tokenLog = new SysMenu
                    {
                        Id = nextId++,
                        MstId = group.Id,
                        Code = "sys_api_log",
                        Name = "令牌日志",
                        Icon = "fa-solid fa-receipt",
                        Type = SysMenuEnum.Tab,
                        Path = "/log",
                        Description = "外部接口（API Token）访问日志",
                        IsVisible = true,
                        IsEnabled = true,
                        IsCustom = false,
                        OrderNo = 2m,
                        CreatedId = 1,
                        TenantId = group.TenantId,
                        OrgId = 0,
                    };
                    db.Insertable(tokenLog).ExecuteCommand();
                    menus.Add(tokenLog);
                    added++;
                }
                else if (tokenLog.MstId != group.Id || tokenLog.OrderNo != 2m)
                {
                    db.Updateable<SysMenu>()
                      .SetColumns(x => new SysMenu { MstId = group.Id, OrderNo = 2m })
                      .Where(x => x.Id == tokenLog.Id)
                      .ExecuteCommand();
                    tokenLog.MstId = group.Id;
                    tokenLog.OrderNo = 2m;
                }

                // 顺手把「令牌日志」的按钮从分组挪到页签下面，否则角色授权页里按钮挂错了父级
                var buttons = menus
                    .Where(x => !x.IsDeleted
                                && x.MstId == group.Id
                                && (x.PermissionCode ?? string.Empty).StartsWith("api_access_log:", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var button in buttons)
                {
                    db.Updateable<SysMenu>()
                      .SetColumns(x => new SysMenu { MstId = tokenLog.Id })
                      .Where(x => x.Id == button.Id)
                      .ExecuteCommand();
                    button.MstId = tokenLog.Id;
                }
            }

            return added;
        }

        /// <summary>
        /// 每个租户补一条默认应用（Code=<c>local</c>，内部前端，地址 <c>/admin</c>）。
        /// </summary>
        /// <remarks>
        /// 菜单的「所属应用」留空本来就等价于当前界面，但下拉框需要能选到 local，
        /// 否则用户想显式指定「当前界面」时没有选项。幂等：该租户已有 local 就跳过。
        /// </remarks>
        /// <returns>本次补种的租户数</returns>
        private static int EnsureSysAppSeed(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_APP", false))
            {
                return 0;
            }

            // 老库升级：HOMEPATH 是后加的列。演示/生产常见 InitDB=false（CodeFirst 不建列），
            // 缺了这一列一 SELECT 就 42703，登录页带应用编码直进会整条链路报错。
            EnsureNullableVarcharColumn(db, "sys_app", "homepage", 300);

            // 老库升级：HOME PATH 是后加的列。演示/生产常见 InitDB=false（CodeFirst 不建列），
            // 缺了这一列一 SELECT 就 42703，登录页带应用编码直进会整条链路报错。
            EnsureNullableVarcharColumn(db, "sys_app", "homepage", 300);

            var tenantCodes = db.DbMaintenance.IsAnyTable("SYS_TENANT", false)
                ? db.Queryable<SysTenant>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted)
                    .Select(x => x.TenantId)
                    .ToList()
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<string>();

            if (tenantCodes.Count == 0)
            {
                tenantCodes.Add(DBConfigHelper.DefaultCode);
            }

            // 平台管理员登录后 TenantId 固定是 PLATFORM（PlatAuthService.InitData(userId, "PLATFORM", …)），
            // 平台菜单的「所属应用」下拉读的就是这个作用域；平台作用域没有内置应用时那列会是空的。
            // 这里有意的和租户行并存：PLATFORM 那一行只服务平台菜单，租户行各自服务自己的菜单。
            if (!tenantCodes.Contains(BrandingScope.PlatformTenantCode, StringComparer.OrdinalIgnoreCase))
            {
                tenantCodes.Add(BrandingScope.PlatformTenantCode);
            }

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == SysAppLocalCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seeded = 0;
            foreach (var tenantCode in tenantCodes)
            {
                if (existing.Contains(tenantCode))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = SysAppLocalCode,
                    Name = "当前界面",
                    AppType = SysAppTypeEnum.Internal,
                    Url = "/admin",
                    IsDefault = true,
                    Description = "后台内置界面（同源），菜单「所属应用」留空或选它都指到这里",
                    IsDeleted = false,
                    IsEnabled = true,
                    TenantId = tenantCode,
                    OrgId = 0,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();

                seeded++;
            }

            // 定时任务服务（BaseCore.JobHost）：独立部署带自己的界面，后台菜单通过「所属应用」+ 菜单路由嵌进来。
            // 菜单指向这里之后，点「运维管理 → 定时任务」打开的就是调度服务自己的任务页（带 Token 的承载页）。
            seeded += SeedJobHostApp(db, tenantCodes);

            // 打印服务（BaseCore.PrintHost）：模板管理 / 网页设计器 / 预览打印，同样独立部署、由菜单嵌进来。
            seeded += SeedPrintHostApp(db, tenantCodes);

            // 报表工作台（BaseCore.ReportHost）：报表/看板列表、设计向导、画布设计，独立部署、由菜单嵌进来。
            seeded += SeedReportHostApp(db, tenantCodes);

            // 文件服务的对象存储（MinIO）：没有菜单挂在它下面，只是把访问地址放进「应用配置」页面；
            // 文件服务读地址时库优先、appsettings 的 FileStorage:Minio:Endpoint 兜底。
            seeded += SeedMinioApp(db, tenantCodes);

            // 存量行的「应用地址 + 主页路径」按当前配置回填：种子只补「缺的应用」，而老库里这三个应用早就存在。
            // 以前只补空 HomePath、从不更新 Url，于是改了 *Host:PublicUrl（换域名、换端口、挂到 IIS 子应用）
            // 之后菜单和免登录桥仍旧用旧地址，公网用户点进去打不开 —— 用户报的就是这个。
            // 这三行是「配置派生」的系统行，不是用户数据，所以每次启动都按配置对齐（MinIO 那行相反：以页面为准）。
            BackfillSideHostApp(db, DBSeedService.JobHostAppCode,
                SideHostPaths.PublicBase(App.Configuration, SideHostPaths.JobSection, SideHostPaths.Job, SideHostPaths.JobDefaultOrigin), JobHostHomePath);
            BackfillSideHostApp(db, DBSeedService.PrintHostAppCode,
                SideHostPaths.PublicBase(App.Configuration, SideHostPaths.PrintSection, SideHostPaths.Print, SideHostPaths.PrintDefaultOrigin), PrintHostHomePath);
            BackfillSideHostApp(db, DBSeedService.ReportHostAppCode,
                SideHostPaths.PublicBase(App.Configuration, SideHostPaths.ReportSection, SideHostPaths.Report, SideHostPaths.ReportDefaultOrigin), ReportHostHomePath);

            return seeded;
        }

        /// <summary>
        /// 任务调度服务的主页路径（写进 <c>SYS_APP.HOMEPATH</c>）：JobHost 的 /jobs 任务列表。
        /// </summary>
        private const string JobHostHomePath = "/jobs";

        /// <summary>
        /// 打印服务的主页路径（写进 <c>SYS_APP.HOMEPATH</c>）：PrintHost 的模板列表页。
        /// 注意不是 <c>/print</c>：应用地址本身已经带固定段 <c>/print</c>，最终地址是 <c>/print/list</c>。
        /// </summary>
        private const string PrintHostHomePath = "/list";

        /// <summary>
        /// 报表工作台的主页路径（写进 <c>SYS_APP.HOMEPATH</c>）：ReportHost 的站点根就是「报表与看板」列表。
        /// </summary>
        private const string ReportHostHomePath = "/";

        /// <summary>
        /// 幂等对齐三个边车应用的「应用地址 + 主页路径」。
        /// </summary>
        /// <remarks>
        /// 与应用有关的地址是**配置派生**的：<c>PublicUrl</c> 只表示对外 origin（可带固定段，见 SideHostPaths），
        /// 主页路径是服务内部路由。改配置后老行必须跟着变，否则菜单/免登录桥还拿旧地址。
        /// 只动未删除的行；用户手工改过同一行的值也会被配置覆盖，这是刻意的（否则改域名永远不生效）。
        /// </remarks>
        private static void BackfillSideHostApp(ISqlSugarClient db, string code, string baseUrl, string homePath)
        {
            var rows = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == code)
                .ToList();

            foreach (var row in rows)
            {
                // 不降级：本机回环地址（演示实例 5199 那种配置）不覆盖已经配好的对外地址。
                // 演示实例与 IIS 部署可能连同一个库，两边各按自己的 PublicUrl 回填就会互相刷地址：
                // 公网域名 → 127.0.0.1 → 公网域名…… 菜单点进去忽好忽坏。
                var targetUrl = IsLoopbackUrl(baseUrl) && !IsLoopbackUrl(row.Url) ? row.Url : baseUrl;

                if (string.Equals(row.Url, targetUrl, StringComparison.Ordinal)
                    && string.Equals(row.HomePath, homePath, StringComparison.Ordinal))
                {
                    continue;
                }

                db.Updateable<SysApp>()
                  .SetColumns(x => new SysApp { Url = targetUrl, HomePath = homePath })
                  .Where(x => x.Id == row.Id)
                  .ExecuteCommand();
            }
        }

        /// <summary>
        /// 地址是不是「本机」：空地址、localhost、127.0.0.0/8、::1 都算。
        /// 只用来判断回填是不是在降级，解析不出来按本机处理（宁可不动库里的对外地址）。
        /// </summary>
        private static bool IsLoopbackUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return true;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return true;
            }

            return uri.IsLoopback
                || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 幂等补「定时任务服务」应用（每个租户一行 + PLATFORM 一行）。
        /// </summary>
        /// <remarks>
        /// 地址取 <c>JobHost:PublicUrl</c> 补上固定段 <c>/job</c>（默认 <c>http://127.0.0.1:5299/job</c>）：
        /// 后台承载页拼菜单路由时是「应用地址 + 菜单 Path」，所以这里存的是**带段的应用基址**，
        /// 菜单里写的 <c>/jobs</c> 才是服务内部路由。
        /// </remarks>
        private static int SeedJobHostApp(ISqlSugarClient db, List<string> tenantCodes)
        {
            var url = SideHostPaths.PublicBase(App.Configuration, SideHostPaths.JobSection, SideHostPaths.Job, SideHostPaths.JobDefaultOrigin);

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == DBSeedService.JobHostAppCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seeded = 0;
            foreach (var tenantCode in tenantCodes)
            {
                if (existing.Contains(tenantCode))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = DBSeedService.JobHostAppCode,
                    Name = "定时任务服务",
                    AppType = SysAppTypeEnum.External,
                    Url = url,
                    HomePath = JobHostHomePath,
                    IsDefault = false,
                    Description = "独立调度服务（BaseCore.JobHost）自带的任务界面；菜单写相对路由（如 /jobs）即可嵌入",
                    IsDeleted = false,
                    IsEnabled = true,
                    TenantId = tenantCode,
                    OrgId = 0,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();

                seeded++;
            }

            return seeded;
        }

        /// <summary>
        /// 幂等补「打印服务」应用（每个租户一行 + PLATFORM 一行）。
        /// </summary>
        /// <remarks>
        /// 地址取 <c>PrintHost:PublicUrl</c> 补上固定段 <c>/print</c>（默认 <c>http://127.0.0.1:5399/print</c>）。
        /// </remarks>
        private static int SeedPrintHostApp(ISqlSugarClient db, List<string> tenantCodes)
        {
            var url = SideHostPaths.PublicBase(App.Configuration, SideHostPaths.PrintSection, SideHostPaths.Print, SideHostPaths.PrintDefaultOrigin);

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == DBSeedService.PrintHostAppCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seeded = 0;
            foreach (var tenantCode in tenantCodes)
            {
                if (existing.Contains(tenantCode))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = DBSeedService.PrintHostAppCode,
                    Name = "打印服务",
                    AppType = SysAppTypeEnum.External,
                    Url = url,
                    HomePath = PrintHostHomePath,
                    IsDefault = false,
                    Description = "独立打印服务（BaseCore.PrintHost）：打印模板管理、网页设计器与预览打印",
                    IsDeleted = false,
                    IsEnabled = true,
                    TenantId = tenantCode,
                    OrgId = 0,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();

                seeded++;
            }

            return seeded;
        }

        /// <summary>内置内部前端应用的编码</summary>
        private const string SysAppLocalCode = "local";

        /// <summary>
        /// 幂等补「报表工作台」应用（每个租户一行 + PLATFORM 一行）。
        /// </summary>
        /// <remarks>
        /// 地址取 <c>ReportHost:PublicUrl</c> 补上固定段 <c>/report</c>（默认 <c>http://127.0.0.1:5499/report</c>）。
        /// 后台报表页用这个地址打开「设计 / 新建 / 运行」，登录页带 <c>?app=reporthost</c>
        /// 走免登录桥也是按它拼目标地址（工作台内部路由由 app.js 自己归一到 <c>/report/reports</c>）。
        /// </remarks>
        private static int SeedReportHostApp(ISqlSugarClient db, List<string> tenantCodes)
        {
            var url = SideHostPaths.PublicBase(App.Configuration, SideHostPaths.ReportSection, SideHostPaths.Report, SideHostPaths.ReportDefaultOrigin);

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == DBSeedService.ReportHostAppCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seeded = 0;
            foreach (var tenantCode in tenantCodes)
            {
                if (existing.Contains(tenantCode))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = DBSeedService.ReportHostAppCode,
                    Name = "报表工作台",
                    AppType = SysAppTypeEnum.External,
                    Url = url,
                    HomePath = ReportHostHomePath,
                    IsDefault = false,
                    Description = "独立报表服务（BaseCore.ReportHost）：报表/看板列表、设计向导、画布设计与运行预览",
                    IsDeleted = false,
                    IsEnabled = true,
                    TenantId = tenantCode,
                    OrgId = 0,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();

                seeded++;
            }

            return seeded;
        }

        /// <summary>
        /// 幂等补「对象存储（MinIO）」应用（每个租户一行 + PLATFORM 一行）。
        /// </summary>
        /// <remarks>
        /// 没有菜单挂在这个编码下面：它存在只是为了把 MinIO 的访问地址放进后台「应用配置」页面，
        /// 让运维改地址不用登服务器。文件服务按 <c>SYS_APP.Code = minio</c> 取地址（库优先），
        /// 库里没有这一行/被停用/删掉时才回落 <c>FileStorage:Minio:Endpoint</c>（见 MinioEndpointResolver）。
        /// 注意只插不更新：这一行建出来以后就以页面上的值为准，别让它每次启动覆盖用户改过的地址。
        /// </remarks>
        private static int SeedMinioApp(ISqlSugarClient db, List<string> tenantCodes)
        {
            var url = (App.Configuration["FileStorage:Minio:Endpoint"] ?? string.Empty).Trim();
            if (url.Length == 0)
            {
                url = "http://127.0.0.1:9000";
            }

            url = url.TrimEnd('/');

            var existing = db.Queryable<SysApp>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.Code == DBSeedService.MinioAppCode)
                .Select(x => x.TenantId)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seeded = 0;
            foreach (var tenantCode in tenantCodes)
            {
                if (existing.Contains(tenantCode))
                {
                    continue;
                }

                db.Insertable(new SysApp
                {
                    Id = YitIdHelper.NextId(),
                    Code = DBSeedService.MinioAppCode,
                    Name = "MinIO 对象存储",
                    AppType = SysAppTypeEnum.External,
                    Url = url,
                    HomePath = null,
                    IsDefault = false,
                    Description = "文件服务的对象存储（S3 兼容）：只在服务端读写，文件下载走本站点 /api/file/stream；改地址等于改 FileStorage:Minio:Endpoint",
                    IsDeleted = false,
                    IsEnabled = true,
                    TenantId = tenantCode,
                    OrgId = 0,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();

                seeded++;
            }

            return seeded;
        }

        /// <summary>
        /// 建一个页签下的操作按钮。
        /// </summary>
        /// <param name="mstId">父页签编号（按钮 Id 从 <c>mstId * 10 + 1</c> 递增）。</param>
        /// <param name="codePrefix">权限码前缀，按钮权限码固定为 <c>{前缀}:{list|add|upd|del}</c>。</param>
        /// <param name="actions">中文动作名（查询/新增/修改/删除）。</param>
        /// <param name="codes">
        /// 显式按钮编号（缺省按 <c>{前缀}_{动作}</c> 生成）。列宽已放宽到 varchar(50)，一般不再需要传；
        /// 保留这个参数是为了让既有短编码（老库里已经写进去的按钮编号）继续稳定复现，不要为了「好看」改名。
        /// </param>
        private static List<SysMenu> CreateButtons(decimal mstId, string codePrefix, string[] actions, string[]? codes = null)
        {
            var buttons = new List<SysMenu>();
            decimal id = mstId * 10 + 1;
            for (var index = 0; index < actions.Length; index++)
            {
                var action = actions[index];
                var suffix = GetActionSuffix(action);
                var explicitCode = codes is not null && index < codes.Length ? codes[index] : null;

                buttons.Add(new SysMenu
                {
                    Id = id,
                    MstId = mstId,
                    Code = string.IsNullOrWhiteSpace(explicitCode) ? $"{codePrefix}_{suffix}" : explicitCode,
                    Name = $"{action}",
                    Type = SysMenuEnum.Button,
                    PermissionCode = $"{codePrefix}:{suffix}",
                    Description = $"{action}",
                    // 敏感按钮（删除日志等）出厂不画界面入口，权限码照常可授权（见 MenuButtonDefaults）。
                    IsVisible = MenuButtonDefaults.ResolveVisible($"{codePrefix}:{suffix}"),
                    // 查询类按钮固定不记操作日志（规则见 MenuLogRules）：list 动作本来就不落日志，
                    // 开关开着只会误导。
                    IsLogOperation = MenuLogRules.ShouldLog($"{codePrefix}:{suffix}"),
                    IsEnabled = true,
                    OrderNo = id - mstId * 10,
                    CreatedId = 1,
                    TenantId = DefOrg,
                    OrgId = 0,
                });
                id++;
            }
            return buttons;
        }

        #endregion

        #region 平台管理初始化数据

        /// <summary>
        /// 初始化平台角色
        /// </summary>
        public static List<PlatRole> InitPlatRole()
        {
            return new List<PlatRole>
            {
                new PlatRole { Id = 1, Name = "超级管理员", Code = "SuperAdmin", IsSys = true, IsSuperAdmin = true,
                    Description = "平台超级管理员，拥有全部权限", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
                new PlatRole { Id = 2, Name = "审计员", Code = "Auditor", IsSys = true, IsSuperAdmin = false,
                    Description = "审计员，可查看操作日志和系统监控", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
                new PlatRole { Id = 3, Name = "运营人员", Code = "Operator", IsSys = true, IsSuperAdmin = false,
                    Description = "运营人员，可管理租户审核和基本配置", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
            };
        }

        /// <summary>
        /// 初始化平台菜单
        /// </summary>
        public static List<PlatMenu> InitPlatMenu()
        {
            var menus = new List<PlatMenu>();

            // 平台首页
            menus.Add(new PlatMenu { Id = 1001, MstId = 0, Code = "plat_home", Name = "首页", Type = SysMenuEnum.Tab,
                Path = "/plat/home", Icon = "fa-solid fa-house", IsVisible = true, OrderNo = 0,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 租户管理
            menus.Add(new PlatMenu { Id = 1010, MstId = 0, Code = "plat_tenant", Name = "租户管理", Type = SysMenuEnum.Menu,
                Icon = "fa-solid fa-hotel", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            menus.Add(new PlatMenu { Id = 1011, MstId = 1010, Code = "plat_tenant_list", Name = "租户列表", Type = SysMenuEnum.Tab,
                Path = "/plat/tenant", Icon = "fa-solid fa-list", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            // 列表页只管新建 + 生命周期（禁用 / 启用 / 改有效期）；审核通过 / 驳回 在「租户审核」页签下
            menus.AddRange(CreatePlatButtons(1011, "plat_tenant", new[] { "查询", "新增", "禁用", "启用", "有效期" }));

            menus.Add(new PlatMenu { Id = 1012, MstId = 1010, Code = "plat_tenant_audit", Name = "租户审核", Type = SysMenuEnum.Tab,
                Path = "/plat/tenant-audit", Icon = "fa-solid fa-user-check", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            // 审核页只做审核：通过 / 驳回
            menus.AddRange(CreatePlatButtons(1012, "plat_tenant", new[] { "审核", "驳回" }));

            // 平台管理
            menus.Add(new PlatMenu { Id = 1020, MstId = 0, Code = "plat_sys", Name = "平台管理", Type = SysMenuEnum.Menu,
                Icon = "fa-solid fa-gear", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            menus.Add(new PlatMenu { Id = 1021, MstId = 1020, Code = "plat_admin", Name = "管理员管理", Type = SysMenuEnum.Tab,
                Path = "/plat/admin", Icon = "fa-solid fa-user", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1021, "plat_user", new[] { "查询", "新增", "修改", "删除", "分配角色" }));

            menus.Add(new PlatMenu { Id = 1022, MstId = 1020, Code = "plat_role", Name = "平台角色", Type = SysMenuEnum.Tab,
                Path = "/plat/role", Icon = "fa-solid fa-users", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1022, "plat_role", new[] { "查询", "新增", "修改", "删除" }));

            menus.Add(new PlatMenu { Id = 1023, MstId = 1020, Code = "plat_menu", Name = "平台菜单", Type = SysMenuEnum.Tab,
                Path = "/plat/menu", Icon = "fa-solid fa-sitemap", IsVisible = true, OrderNo = 3,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1023, "plat_menu", new[] { "查询", "新增", "修改", "删除" }));

            menus.Add(new PlatMenu { Id = 1024, MstId = 1020, Code = "plat_config", Name = "平台配置", Type = SysMenuEnum.Tab,
                Path = "/plat/config", Icon = "fa-solid fa-sliders", IsVisible = true, OrderNo = 4,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1024, "plat_config", new[] { "查询", "新增", "修改", "删除" }));

            // 平台操作日志（只读查询 + 清理历史）
            menus.Add(new PlatMenu { Id = 1025, MstId = 1020, Code = "plat_operation_log", Name = "平台操作日志", Type = SysMenuEnum.Tab,
                Path = "/plat/operation-log", Icon = "fa-solid fa-clipboard-list", IsVisible = true, OrderNo = 5,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1025, "plat_operation_log", new[] { "查询", "删除" }));

            // 应用配置：平台菜单的「所属应用」下拉取的是平台作用域（PLATFORM）下的应用行
            menus.Add(new PlatMenu { Id = 1026, MstId = 1020, Code = "plat_app", Name = "应用配置", Type = SysMenuEnum.Tab,
                Path = "/plat/app", Icon = "fa-solid fa-layer-group", IsVisible = true, OrderNo = 6,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1026, "sys_app", new[] { "查询", "新增", "修改", "删除" }));

            // 接口令牌：平台侧对接方的 API Token，只能授权平台接口（Plat* 控制器）
            menus.Add(new PlatMenu { Id = 1027, MstId = 1020, Code = "plat_api_token", Name = "接口令牌", Type = SysMenuEnum.Tab,
                Path = "/plat/api-token", Icon = "fa-solid fa-key", IsVisible = true, OrderNo = 7,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1027, "plat_api_token", new[] { "查询", "新增", "修改", "删除" }));
            // 重新生成：编号与权限码都按规范口径（plat_api_token_regenerate / plat_api_token:regenerate）
            menus.Add(new PlatMenu
            {
                Id = 10275, MstId = 1027, Code = "plat_api_token_regenerate", Name = "重新生成",
                Type = SysMenuEnum.Button, PermissionCode = "plat_api_token:regenerate",
                IsVisible = true, OrderNo = 5,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0,
            });

            // 平台管理 → 联表查询演示（需求 5 的样板页：演示列设置如何配置接口返回的联表字段）
            menus.Add(new PlatMenu { Id = 1028, MstId = 1020, Code = "plat_join_demo", Name = "联表查询演示", Type = SysMenuEnum.Tab,
                Path = "/plat/join-demo", Icon = "fa-solid fa-table-columns", IsVisible = true, OrderNo = 8,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1028, "ui_join_demo", new[] { "查询" }));

            // ===== 运维管理（平台分组） =====
            // 与租户侧的「运维管理」同一个语义：定时任务 / 执行日志 / 在线用户；
            // 数据库连接也从「基础数据」挪到这里（页面路由保持不变，仍是 /plat/basedata/db-connection）。
            menus.Add(new PlatMenu { Id = 1030, MstId = 0, Code = "plat_ops", Name = "运维管理", Type = SysMenuEnum.Menu,
                Icon = "fa-solid fa-screwdriver-wrench", IsVisible = true, OrderNo = 5,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 平台侧定时任务同样走后台内置网格 /admin/plat/ops/job（Path 是站内路由、AppCode 为空），
            // 平台身份打开时能看到全部租户的任务（服务层按平台身份走 ForPlatform）。
            menus.Add(new PlatMenu { Id = 1031, MstId = 1030, Code = "plat_ops_job", Name = "定时任务", Type = SysMenuEnum.Tab,
                Path = "/plat/ops/job", AppCode = null, Icon = "fa-solid fa-clock", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1031, "plat_job", new[] { "查询" }));

            menus.Add(new PlatMenu { Id = 1032, MstId = 1030, Code = "plat_ops_job_log", Name = "任务执行日志", Type = SysMenuEnum.Tab,
                Path = "/plat/ops/job-log", Icon = "fa-solid fa-list-check", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1032, "plat_job_log", new[] { "查询" }));

            menus.Add(new PlatMenu { Id = 1033, MstId = 1030, Code = "plat_ops_online", Name = "在线用户", Type = SysMenuEnum.Tab,
                Path = "/plat/online", Icon = "fa-solid fa-signal", IsVisible = true, OrderNo = 3,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 数据库连接：从「基础数据」挪进运维管理（页面本身没变，只管入口位置）
            menus.Add(new PlatMenu { Id = 1034, MstId = 1030, Code = "plat_basedata_db", Name = "数据库连接", Type = SysMenuEnum.Tab,
                Path = "/plat/basedata/db-connection", Icon = "fa-solid fa-plug", IsVisible = true, OrderNo = 4,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 文件管理：与租户侧 /admin/file 同一套后端（File 控制器 + SYS_FILE），
            // 平台身份不过租户过滤器，所以这里看得到所有租户上传的文件。
            menus.Add(new PlatMenu { Id = 1035, MstId = 1030, Code = "plat_ops_file", Name = "文件管理", Type = SysMenuEnum.Tab,
                Path = "/plat/file", Icon = "fa-regular fa-folder-open", IsVisible = true, OrderNo = 5,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1035, "file", new[] { "查询", "上传", "删除" }));

            // 打印模板：与租户侧 /admin/sys/print 同一套后端（SysPrintTemplate 控制器 + SYS_PRINT_TEMPLATE），
            // 平台权限码同样用 sys_print_template:*；页面在 /admin/plat/ops/print，多一个「归属」列。
            menus.Add(new PlatMenu { Id = 1036, MstId = 1030, Code = "plat_ops_print", Name = "打印模板", Type = SysMenuEnum.Tab,
                Path = "/plat/ops/print", Icon = "fa-solid fa-file-lines", IsVisible = true, OrderNo = 6,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1036, "sys_print_template", new[] { "查询", "新增", "修改", "删除" }));

            return menus;
        }

        private static List<PlatMenu> CreatePlatButtons(decimal mstId, string codePrefix, string[] actions)
        {
            var buttons = new List<PlatMenu>();
            decimal id = mstId * 10 + 1;
            foreach (var action in actions)
            {
                var actionSuffix = action switch
                {
                    "查询" => "list", "新增" => "add", "修改" => "upd", "删除" => "del",
                    "审核" => "audit", "驳回" => "reject", "禁用" => "disable", "启用" => "enable",
                    "有效期" => "expire",
                    "分配角色" => "assign_role",
                    "上传" => "upload",
                    _ => action
                };
                buttons.Add(new PlatMenu
                {
                    Id = id,
                    MstId = mstId,
                    Code = $"{codePrefix}:{actionSuffix}",
                    Name = action,
                    Type = SysMenuEnum.Button,
                    PermissionCode = $"{codePrefix}:{actionSuffix}",
                    IsVisible = MenuButtonDefaults.ResolveVisible($"{codePrefix}:{actionSuffix}"),
                    // 查询类按钮固定不记操作日志（与系统菜单同一规则，见 MenuLogRules）。
                    IsLogOperation = MenuLogRules.ShouldLog($"{codePrefix}:{actionSuffix}"),
                    OrderNo = id - mstId * 10,
                    CreatedId = 1, TenantId = "PLATFORM", OrgId = 0,
                });
                id++;
            }
            return buttons;
        }

        /// <summary>
        /// 初始化平台角色-菜单权限（超级管理员拥有全部菜单权限）
        /// </summary>
        public static List<PlatRolePermission> InitPlatRolePermission()
        {
            var permissions = new List<PlatRolePermission>();
            var allMenus = InitPlatMenu();
            decimal permId = 10001;
            foreach (var menu in allMenus)
            {
                permissions.Add(new PlatRolePermission
                {
                    Id = permId++,
                    MstId = 1, // 超级管理员角色
                    MenuId = menu.Id,
                    CreatedId = 1, TenantId = "PLATFORM", OrgId = 0,
                });
            }
            return permissions;
        }

        /// <summary>
        /// 初始化平台用户-角色关联（admin 关联超级管理员）
        /// </summary>
        public static List<PlatRoleUser> InitPlatRoleUser()
        {
            return new List<PlatRoleUser>
            {
                new PlatRoleUser { Id = 1, UserId = 1, RoleId = 1, CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
            };
        }

        #endregion
    }
}