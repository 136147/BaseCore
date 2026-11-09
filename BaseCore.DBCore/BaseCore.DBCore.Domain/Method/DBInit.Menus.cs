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
    /// DBInit 的分部实现：权限码补齐 / 菜单种子辅助。
    /// </summary>
    public static partial class DBInit
    {
        private static string GetActionSuffix(string action)
        {
            return action switch
            {
                "查询" => "list",
                "新增" => "add",
                "修改" => "upd",
                "删除" => "del",
                _ => action
            };
        }

        /// <summary>
        /// 一条按钮权限的补种定义：父菜单按 Code 定位，按钮 Code 默认取「前缀_后缀」。
        /// 注意 SYS_MENU.Code 只有 20 字符（varchar(20)），前缀太长时要显式给 Code，
        /// 否则插入会报 `22001: value too long for type character varying(20)`。
        /// </summary>
        private sealed record PermissionMenuSeed(string ParentCode, string Prefix, string Suffix, string Name, string? Code = null);

        /// <summary>菜单编号列长度上限（SYS_MENU.Code / PLAT_MENU.Code 都是 varchar(20)）。</summary>
        private const int MenuCodeMaxLength = 20;

        /// <summary>系统侧（SYS_MENU）需要补齐的按钮权限：父菜单 Code → 按钮权限码。</summary>
        private static readonly PermissionMenuSeed[] SystemPermissionSeeds =
        {
            new("file", "file", "list", "查询"),
            // 上传原来借用 file:add（“新增”），但文件管理并没有新增能力；预览也借用了 file:list。
            // 这两个动作各自有语义，拆成独立权限码，授权弹窗里才能分别勾选「上传 / 预览 / 删除」。
            new("file", "file", "upload", "上传"),
            new("file", "file", "preview", "预览"),
            new("file", "file", "del", "删除"),
            // 预览页的「下载」是独立的取数据动作（会真的把文件内容发出去），单独授权更稳妥。
            new("file", "file", "download", "下载"),
            // 令牌日志从顶层「日志管理」挪到「日志管理」分组下的「令牌日志」页签，按钮的父菜单跟着换
            new("sys_api_log", "api_access_log", "list", "查询"),
            new("sys_api_log", "api_access_log", "del", "删除"),
            new("sys_import_config", "sys_import_config", "list", "查询", "import_cfg_list"),
            new("sys_import_config", "sys_import_config", "add", "新增", "import_cfg_add"),
            new("sys_import_config", "sys_import_config", "upd", "修改", "import_cfg_upd"),
            new("sys_import_config", "sys_import_config", "del", "删除", "import_cfg_del"),
            new("sys_import_config", "sys_import_config", "template", "下载模板", "import_cfg_tpl"),
            new("sys_tenant_config", "sys_tenant_config", "list", "查询", "tenant_cfg_list"),
            new("sys_tenant_config", "sys_tenant_config", "upd", "修改", "tenant_cfg_upd"),
            new("sys_user", "sys_user", "template", "下载模板"),
            new("sys_user", "sys_user", "export", "导出"),
            new("sys_user", "sys_user", "import", "导入"),
            new("sys_param", "sys_param", "template", "下载模板"),
            new("sys_param", "sys_param", "export", "导出"),
            new("sys_param", "sys_param", "import", "导入"),
            // 租户菜单页也有导入导出（TreeDetailPanel/EntityCrud 传了 TransferCode=sys_menu），
            // 但 sys_menu 原本只有 查询/新增/修改/删除，所以这三个按钮一直是“默认可见”。
            new("sys_menu", "sys_menu", "template", "下载模板", "sys_menu_tpl"),
            new("sys_menu", "sys_menu", "export", "导出", "sys_menu_exp"),
            new("sys_menu", "sys_menu", "import", "导入", "sys_menu_imp"),
            // 编号规则页的行内「预览」「生成」是纯业务动作，走的是自定义接口动作名（不是 list/add），
            // 权限码必须显式声明，否则授权弹窗里根本勾不到。
            new("sys_number_rule", "sys_number_rule", "preview", "预览号码", "num_rule_preview"),
            new("sys_number_rule", "sys_number_rule", "generate", "生成号码", "num_rule_generate"),
            // 租户管理端「操作日志」页：只读查询 + 清理历史日志（写入由全局操作日志过滤器完成，页面没有新增/修改）。
            new("sys_operation_log", "sys_op_log", "list", "查询"),
            new("sys_operation_log", "sys_op_log", "del", "删除"),
            // 租户管理端「流水号日志」页：生成时自动写 SYS_NUMBER_LOG，页面只读 + 可清理历史行。
            new("sys_number_log", "sys_number_log", "list", "查询"),
            new("sys_number_log", "sys_number_log", "del", "删除"),
            // 租户管理端「应用配置」页：前后端都要管的是内部/外部前端服务（SYS_APP）本身，四个常规按钮即可。
            new("sys_app", "sys_app", "list", "查询"),
            new("sys_app", "sys_app", "add", "新增"),
            new("sys_app", "sys_app", "upd", "修改"),
            new("sys_app", "sys_app", "del", "删除"),
            new("sys_api_token", "sys_api_token", "list", "查询"),
            new("sys_api_token", "sys_api_token", "add", "申请"),
            new("sys_api_token", "sys_api_token", "upd", "修改"),
            new("sys_api_token", "sys_api_token", "del", "删除"),
            // 重新生成必须显式给 Code：不写会拼成 sys_api_token_regenerate（24 字符），
            // 超过编号列 20 字符上限 → 整条被跳过并记“菜单编号超长跳过”错误日志。
            // 权限码仍是 sys_api_token:regenerate（按 PermissionCode 判定），换成短编号不影响授权。
            new("sys_api_token", "sys_api_token", "regenerate", "重新生成", "api_token_regen"),
            // 租户管理端「数据库连接」页：连接串加密存储，页面只做常规增删改查。
            // 前缀 sys_db_connection 有 17 字符，按钮编号必须显式给短名，否则拼出来超 20 字符会被跳过。
            new("sys_db_connection", "sys_db_connection", "list", "查询", "dbconn_list"),
            new("sys_db_connection", "sys_db_connection", "add", "新增", "dbconn_add"),
            new("sys_db_connection", "sys_db_connection", "upd", "修改", "dbconn_upd"),
            new("sys_db_connection", "sys_db_connection", "del", "删除", "dbconn_del"),
            new("sys_db_connection", "sys_db_connection", "test", "测试连接", "dbconn_test"),
            // 租户管理端「定时任务」页：配置 + 启停（启停动作名是 SetStatus，权限码约定会映射到 upd，
            // 但页面把「启停」当独立按钮展示，所以单独给一条 setstatus 码，方便按角色细粒度授权）。
            new("sys_job", "sys_job", "list", "查询"),
            new("sys_job", "sys_job", "add", "新增"),
            new("sys_job", "sys_job", "upd", "修改"),
            new("sys_job", "sys_job", "del", "删除"),
            new("sys_job", "sys_job", "setstatus", "启用/停用"),
            // 运维管理 → 任务执行日志：只读，所以只有一条查询码
            new("sys_job_log", "sys_job_log", "list", "查询"),
        };

        /// <summary>平台侧（PLAT_MENU）需要补齐的按钮权限。</summary>
        private static readonly PermissionMenuSeed[] PlatformPermissionSeeds =
        {
            new("plat_tenant_list", "plat_tenant", "add", "新增"),
            new("plat_tenant_list", "plat_tenant", "upd", "修改"),
            new("plat_tenant_list", "plat_tenant", "del", "删除"),
            // 状态弹窗（租户列表 / 租户审核共用 TenantStatusActions）按页签分工：
            // 列表页负责生命周期（禁用 / 启用 / 改有效期），审核页只负责审核（通过 / 驳回）。
            new("plat_tenant_list", "plat_tenant", "expire", "修改有效期", "plat_tenant_expire"),
            new("plat_tenant_audit", "plat_tenant", "reject", "驳回"),
            // 平台配置页三处写操作各自成码，避免“能进页面就能改品牌/关验证码”这种越权。
            new("plat_config", "plat_config", "brand", "界面品牌", "plat_config_brand"),
            new("plat_config", "plat_config", "login_captcha", "登录验证码", "plat_cfg_captcha"),
            new("plat_config", "plat_config", "single_login", "单点登录", "plat_cfg_single"),
            // 平台管理端「平台操作日志」页：只读查询 + 清理历史日志。
            new("plat_operation_log", "plat_op_log", "list", "查询"),
            new("plat_operation_log", "plat_op_log", "del", "删除"),
            // 平台「日志管理」分组下的「平台令牌日志」
            new("plat_api_log", "plat_api_log", "list", "查询"),
            new("plat_api_log", "plat_api_log", "del", "删除"),
            // 平台管理端「应用配置」页：平台菜单的「所属应用」从这里维护。
            new("plat_app", "plat_app", "list", "查询"),
            new("plat_app", "plat_app", "add", "新增"),
            new("plat_app", "plat_app", "upd", "修改"),
            new("plat_app", "plat_app", "del", "删除"),
            // 平台管理端「接口令牌」页：平台侧对接方的 API Token（只能授权平台接口 Plat*）。
            // 「重新生成」的默认编号 plat_api_token_regenerate 超 20 字符，显式给短编号。
            new("plat_api_token", "plat_api_token", "list", "查询"),
            new("plat_api_token", "plat_api_token", "add", "新增"),
            new("plat_api_token", "plat_api_token", "upd", "修改"),
            new("plat_api_token", "plat_api_token", "del", "删除"),
            new("plat_api_token", "plat_api_token", "regenerate", "重新生成", "plat_api_token_regen"),
            // 平台管理端「数据库连接」页（平台自己的连接清单，与租户/模板互不可见）
            new("plat_db_connection", "plat_db_connection", "list", "查询", "plat_dbconn_list"),
            new("plat_db_connection", "plat_db_connection", "add", "新增", "plat_dbconn_add"),
            new("plat_db_connection", "plat_db_connection", "upd", "修改", "plat_dbconn_upd"),
            new("plat_db_connection", "plat_db_connection", "del", "删除", "plat_dbconn_del"),
            new("plat_db_connection", "plat_db_connection", "test", "测试连接", "plat_dbconn_test"),
            // 平台「运维管理」：定时任务与执行日志都是跨租户只读视图（改任务在租户后台各自维护）
            new("plat_ops_job", "plat_job", "list", "查询"),
            new("plat_ops_job_log", "plat_job_log", "list", "查询"),
        };

        /// <summary>
        /// 幂等补齐后加的菜单权限码（按钮行）。
        /// </summary>
        /// <remarks>
        /// 只在启动时跑：按权限码查重，缺哪条补哪条；被软删过的复活（软删行占着 code 唯一索引，重插会撞键）；
        /// 父菜单不存在（更老的库）就整条跳过。补齐后的码会出现在「角色授权」弹窗里，可勾选下发。
        /// </remarks>
        public static void EnsurePermissionMenus(ISqlSugarClient db)
        {
            var added = EnsureSystemPermissionMenus(db) + EnsurePlatformPermissionMenus(db);
            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐菜单权限码 {added} 条", "DBInit");
            }
        }

        /// <summary>
        /// 清理「全局」菜单副本：<c>TENANTID</c> 为空、且同 Code 已经有租户副本的行。
        /// 菜单查询包含全局行（IncludeGlobalRows），这类行会让每个租户都多看到一个同名菜单；
        /// 它们多是早期测试或手工插库留下的，这里连同它的按钮行、角色授权一起硬删（幂等）。
        /// </summary>
        private static int RemoveGlobalMenuDuplicates(ISqlSugarClient db, List<SysMenu> menus)
        {
            var globals = menus
                .Where(x => string.IsNullOrWhiteSpace(x.TenantId))
                .Where(x => menus.Any(y => y.Id != x.Id
                                           && !string.IsNullOrWhiteSpace(y.TenantId)
                                           && string.Equals(y.Code, x.Code, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (globals.Count == 0)
            {
                return 0;
            }

            var ids = new HashSet<decimal>(globals.Select(x => x.Id));
            // 按钮挂在 MstId 上，可能有几级，转几圈到收敛
            for (var round = 0; round < 3; round++)
            {
                var children = menus.Where(x => ids.Contains(x.MstId) && !ids.Contains(x.Id)).Select(x => x.Id).ToList();
                if (children.Count == 0)
                {
                    break;
                }

                foreach (var child in children)
                {
                    ids.Add(child);
                }
            }

            var idList = ids.ToList();
            var perms = db.Deleteable<SysRolePermission>().Where(x => idList.Contains(x.MenuId)).ExecuteCommand();
            var removed = db.Deleteable<SysMenu>().Where(x => idList.Contains(x.Id)).ExecuteCommand();
            menus.RemoveAll(x => ids.Contains(x.Id));
            LogSaveHelper.LogSaveError($"清理全局重复菜单 {globals.Count} 个（含按钮共 {removed} 行、角色授权 {perms} 行）：{string.Join("、", globals.Select(x => x.Code))}", "DBInit");
            return removed;
        }

        /// <summary>
        /// 给每个租户补一份「操作日志」导入配置：<c>ImportEnabled=false</c>、<c>ExportEnabled=true</c>。
        /// </summary>
        /// <remarks>
        /// 之前日志类页面只有 <c>ShowButtons</c> 一个总开关：关掉就把导出也一起关了，
        /// 打开又会出现没有意义的「模板/导入」。拆成两个开关后，这里按“只导出”种一份配置，
        /// 页面上就只剩「导出」按钮。幂等：某租户已经有 <see cref="OperationLogEntity"/> 的配置就跳过。
        /// </remarks>
        /// <returns>本次补种的租户数</returns>
        private static int EnsureLogExportConfigs(ISqlSugarClient db)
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
                .Where(x => !x.IsDeleted && x.Entity == OperationLogEntity)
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

                var config = new SysImportConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = "sys_op_log",
                    Name = "操作日志",
                    Entity = OperationLogEntity,
                    SheetName = "操作日志",
                    Type = 0,
                    MatchField = "id",
                    AllowUpdate = false,
                    ShowButtons = true,
                    ImportEnabled = false,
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
                foreach (var (column, title) in OperationLogExportColumns)
                {
                    db.Insertable(new SysImportConfigField
                    {
                        Id = YitIdHelper.NextId(),
                        MstId = config.Id,
                        Column = column,
                        Title = title,
                        Required = false,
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

                seeded++;
            }

            return seeded;
        }

        /// <summary>操作日志实体名（导入导出配置按实体名挂到页面按钮上）</summary>
        private const string OperationLogEntity = "SysOperationLog";

        /// <summary>操作日志导出的列（字段名 = 实体属性名，大小写不敏感）</summary>
        private static readonly (string Column, string Title)[] OperationLogExportColumns =
        [
            ("operatedTime", "操作时间"),
            ("operatorName", "操作人"),
            ("operatorCode", "账号"),
            ("module", "模块"),
            ("actionName", "操作"),
            ("apiPath", "接口地址"),
            ("httpMethod", "请求方法"),
            ("targetId", "对象标识"),
            ("isSuccess", "是否成功"),
            ("statusCode", "状态码"),
            ("durationMs", "耗时(毫秒)"),
            ("clientIp", "客户端IP"),
            ("errorMessage", "错误信息")
        ];

        /// <summary>
        /// 平台权限按钮种子。按 <see cref="PermissionMenuSeed.ParentCode"/> 找到每个租户的父菜单副本逐条补按钮，
        /// 保证新增的权限码在每个租户里都可用。
        /// </summary>
        private static int EnsureSystemPermissionMenus(ISqlSugarClient db)
        {
            var menus = db.Queryable<SysMenu>().ToList();
            // 菜单查询会带上 TENANTID 为空（全局）的行，所以这种行一旦和某个租户副本同 Code，
            // 每个租户的导航里都会多出一个同名菜单（DEFAULT 曾出现两个「租户配置」）。
            // 先幂等清理这类历史脏数据，再补页签/按钮，避免继续给全局行种按钮。
            var added = RemoveGlobalMenuDuplicates(db, menus);
            // 先补「操作日志」「租户配置」页签（老库没有这两个菜单），再补按钮权限，否则按钮种子找不到父菜单会被跳过。
            added += EnsureSysOperationLogMenu(db, menus)
                        + EnsureSysTenantConfigMenu(db, menus)
                        + EnsureSysNumberLogMenu(db, menus)
                        + EnsureSysAppMenu(db, menus)
                        + EnsureSysApiTokenMenu(db, menus)
                        + EnsureSysDbConnectionMenu(db, menus)
                        + EnsureSysLogGroupMenu(db, menus)
                        + MigrateFileUploadPermission(db, menus);
            // 运维管理分组（定时任务 / 任务执行日志 / 在线用户）：建分组，顺带把 sys_job 从「系统管理」改挂过去
            added += EnsureSysOpsMenu(db, menus);
            var nextId = GetNextMenuId(db, "sys_menu");

            foreach (var seed in SystemPermissionSeeds)
            {
                var permissionCode = seed.Prefix + ":" + seed.Suffix;

                // 编号列只有 20 字符：超长说明这条种子没显式给 Code，跳过并记日志，别让整段补齐被打断
                var menuCode = seed.Code ?? seed.Prefix + "_" + seed.Suffix;
                if (menuCode.Length > MenuCodeMaxLength)
                {
                    LogSaveHelper.LogSaveError($"菜单编号超长跳过：{menuCode}（请在 PermissionMenuSeed 里指定 Code）", "DBInit");
                    continue;
                }

                // 同一个父菜单在多个租户里都有副本（DEFAULT 基线、BASEDATA 模板、各租户界面的拷贝），
                // 每个副本都要有自己的按钮行，否则新加的权限码只会落在第一个租户里。
                var parents = menus
                    .Where(x => !x.IsDeleted && string.Equals(x.Code, seed.ParentCode, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (parents.Count == 0)
                {
                    continue;
                }

                foreach (var parent in parents)
                {
                    // 空租户（全局）父行是脏数据，上面 RemoveGlobalMenuDuplicates 已清理；
                    // 这里再兜一层，绝不给全局行种按钮，否则按钮也只对全部租户可见。
                    if (string.IsNullOrWhiteSpace(parent.TenantId))
                    {
                        continue;
                    }

                    var tenantId = parent.TenantId ?? string.Empty;
                    var existed = menus.FirstOrDefault(x => string.Equals(x.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase)
                                                            && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                    if (existed is not null)
                    {
                        if (existed.IsDeleted)
                        {
                            db.Updateable<SysMenu>()
                              .SetColumns(x => new SysMenu { IsDeleted = false, IsEnabled = true })
                              .Where(x => x.Id == existed.Id)
                              .ExecuteCommand();
                            existed.IsDeleted = false;
                            added++;
                        }

                        continue;
                    }

                    var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
                    var row = new SysMenu
                    {
                        Id = nextId++,
                        MstId = parent.Id,
                        Code = menuCode,
                        Name = seed.Name,
                        Type = SysMenuEnum.Button,
                        PermissionCode = permissionCode,
                        Description = seed.Name,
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
            }

            return added;
        }

        /// <summary>
        /// 文件管理按钮权限的语义迁移（2026-11）：上传原来借用 file:add（“新增”），预览借用 file:list。
        /// 这里把在线的 file:add 行**原地改名**成 file_upload / file:upload —— 保留 Id，
        /// 已经授给角色的授权行（SYS_ROLE_PERMISSION.MenuId）继续有效；库里没有 file:add 也不要紧，
        /// 下面的种子会补一条全新的 file:upload。
        /// </summary>
        private static int MigrateFileUploadPermission(ISqlSugarClient db, List<SysMenu> menus)
        {
            const string uploadCode = "file_upload";
            const string uploadPermission = "file:upload";

            var legacy = menus
                .Where(x => !x.IsDeleted && string.Equals(x.PermissionCode, "file:add", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (legacy.Count == 0)
            {
                return 0;
            }

            var renamed = 0;
            foreach (var row in legacy)
            {
                // 同租户下已经有 file_upload（如历史手工建过）就跳过，避免撞 (Code, TenantId) 唯一索引
                var conflict = menus.Any(x => !x.IsDeleted
                                              && x.Id != row.Id
                                              && string.Equals(x.Code, uploadCode, StringComparison.OrdinalIgnoreCase)
                                              && string.Equals(x.TenantId, row.TenantId, StringComparison.OrdinalIgnoreCase));
                if (conflict)
                {
                    continue;
                }

                db.Updateable<SysMenu>()
                  .SetColumns(x => new SysMenu
                  {
                      Code = uploadCode,
                      Name = "上传",
                      PermissionCode = uploadPermission,
                      Description = "上传",
                  })
                  .Where(x => x.Id == row.Id)
                  .ExecuteCommand();

                row.Code = uploadCode;
                row.Name = "上传";
                row.PermissionCode = uploadPermission;
                row.Description = "上传";
                renamed++;
            }

            return renamed;
        }

        /// <summary>
        /// 按「租户列表 / 租户审核」的职责重新归位状态按钮：
        /// 审核页挂「审核通过 / 驳回」，列表页挂「禁用 / 启用 / 修改有效期」。
        /// </summary>
        /// <remarks>
        /// 历史种子先全部种在「租户列表」，后来又整体搬到「租户审核」。
        /// 现在两页功能分开：列表只管生命周期，审核只管通过/驳回，
        /// 所以要把 disable/enable/expire 搬回列表、audit 留在审核页。
        /// 存量库就地搬迁：只改父节点与排序、不动 Id，已有授权行继续有效。
        /// </remarks>
        private static int MigrateTenantAuditMenus(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var auditMenu = menus.FirstOrDefault(x => !x.IsDeleted
                && string.Equals(x.Code, "plat_tenant_audit", StringComparison.OrdinalIgnoreCase));
            var listMenu = menus.FirstOrDefault(x => !x.IsDeleted
                && string.Equals(x.Code, "plat_tenant_list", StringComparison.OrdinalIgnoreCase));
            if (auditMenu is null || listMenu is null)
            {
                return 0;
            }

            return MoveTenantStatusButtons(db, menus, auditMenu.Id, "plat_tenant:audit", "plat_tenant:reject")
                 + MoveTenantStatusButtons(db, menus, listMenu.Id, "plat_tenant:disable", "plat_tenant:enable", "plat_tenant:expire");
        }

        /// <summary>把一组权限码对应的按钮行挪到指定父菜单下，顺序追加到该父菜单末尾（不动 Id）。</summary>
        private static int MoveTenantStatusButtons(ISqlSugarClient db, List<PlatMenu> menus, decimal parentId, params string[] permissionCodes)
        {
            var moved = 0;
            foreach (var permissionCode in permissionCodes)
            {
                var row = menus.FirstOrDefault(x => string.Equals(x.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase));
                if (row is null || row.MstId == parentId)
                {
                    continue;
                }

                var order = menus.Where(x => x.MstId == parentId).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
                db.Updateable<PlatMenu>()
                  .SetColumns(x => new PlatMenu { MstId = parentId, OrderNo = order })
                  .Where(x => x.Id == row.Id)
                  .ExecuteCommand();

                row.MstId = parentId;
                row.OrderNo = order;
                moved++;
            }

            return moved;
        }

        private static int EnsurePlatformPermissionMenus(ISqlSugarClient db)
        {
            var added = MigrateTenantAuditMenus(db) + EnsurePlatOperationLogMenu(db) + EnsurePlatAppMenu(db)
                        + EnsurePlatLogGroupMenu(db) + EnsurePlatApiTokenMenu(db) + EnsurePlatDbConnectionMenu(db);
            var menus = db.Queryable<PlatMenu>().ToList();
            var nextId = GetNextMenuId(db, "plat_menu");

            foreach (var seed in PlatformPermissionSeeds)
            {
                var permissionCode = seed.Prefix + ":" + seed.Suffix;
                var existed = menus.FirstOrDefault(x => string.Equals(x.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase));
                if (existed is not null)
                {
                    if (existed.IsDeleted)
                    {
                        db.Updateable<PlatMenu>()
                          .SetColumns(x => new PlatMenu { IsDeleted = false, IsEnabled = true })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                        existed.IsDeleted = false;
                        added++;
                    }

                    continue;
                }

                // 编号列只有 20 字符：超长说明这条种子没显式给 Code，跳过并记日志，别让整段补齐被打断
                var menuCode = seed.Code ?? seed.Prefix + "_" + seed.Suffix;
                if (menuCode.Length > MenuCodeMaxLength)
                {
                    LogSaveHelper.LogSaveError($"菜单编号超长跳过：{menuCode}（请在 PermissionMenuSeed 里指定 Code）", "DBInit");
                    continue;
                }

                var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, seed.ParentCode, StringComparison.OrdinalIgnoreCase));
                if (parent is null)
                {
                    continue;
                }

                var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
                var row = new PlatMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = menuCode,
                    Name = seed.Name,
                    Type = SysMenuEnum.Button,
                    PermissionCode = permissionCode,
                    Description = seed.Name,
                    IsVisible = true,
                    IsEnabled = true,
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
        /// 补建租户管理端「操作日志」页签（老库升级用：InitSysMenu 只在首次初始化时执行）。
        /// 每个有 sys 菜单副本的租户都要有自己的页签行；按钮由 SystemPermissionSeeds 统一补齐。
        /// </summary>
        private static int EnsureSysOperationLogMenu(ISqlSugarClient db, List<SysMenu> menus)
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
                var existed = menus.Any(x => !x.IsDeleted
                                             && string.Equals(x.Code, "sys_operation_log", StringComparison.OrdinalIgnoreCase)
                                             && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (existed)
                {
                    continue;
                }

                var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = "sys_operation_log",
                    Name = "操作日志",
                    Icon = "fa-solid fa-clipboard-list",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/operation-log",
                    Description = "查看租户管理端的操作日志",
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
        /// 补建租户管理端「租户配置」页签（老库升级用：InitSysMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 页面（<c>TenantConfig.razor</c>、路由 <c>/admin/sys/tenant-config</c>）早就有了，但菜单行一直没种，
        /// 结果新开的租户（例如 G2）左侧导航里根本看不到入口，只能手敲 URL 进去。
        /// 与「操作日志」一样：每个有 <c>sys</c> 菜单副本的租户都要补一行；按钮由 <c>SystemPermissionSeeds</c>
        /// 里的 <c>tenant_cfg_list</c>/<c>tenant_cfg_upd</c> 统一补齐（编号只有 20 字符，不能靠 CreateButtons 拼）。
        /// </remarks>
        private static int EnsureSysTenantConfigMenu(ISqlSugarClient db, List<SysMenu> menus)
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
                var existed = menus.Any(x => !x.IsDeleted
                                             && string.Equals(x.Code, "sys_tenant_config", StringComparison.OrdinalIgnoreCase)
                                             && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (existed)
                {
                    continue;
                }

                // 排在「系统配置」后面：找同级里 OrderNo=6 的那条，插在它和后面一档之间
                var siblings = menus.Where(x => x.MstId == parent.Id).ToList();
                var configOrder = siblings
                    .Where(x => string.Equals(x.Code, "sys_config", StringComparison.OrdinalIgnoreCase))
                    .Select(x => (decimal?)x.OrderNo)
                    .FirstOrDefault();
                var orderNo = configOrder.HasValue
                    ? configOrder.Value + 0.5m
                    : siblings.Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = "sys_tenant_config",
                    Name = "租户配置",
                    Icon = "fa-solid fa-palette",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/tenant-config",
                    Description = "配置当前租户的品牌、登录与租户参数",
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
        /// 补建租户管理端「数据库连接」页签（老库升级用：InitMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 连接串在服务层加密落库（列上还带 [JsonIgnore]），页面永远拿不到明文；
        /// 按钮权限由 <c>SystemPermissionSeeds</c> 里的 dbconn_* 统一补，按钮父级是页签本身。
        /// </remarks>
        private static int EnsureSysDbConnectionMenu(ISqlSugarClient db, List<SysMenu> menus)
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
                var existed = menus.Any(x => !x.IsDeleted
                                             && string.Equals(x.Code, "sys_db_connection", StringComparison.OrdinalIgnoreCase)
                                             && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (existed)
                {
                    continue;
                }

                // 排在「接口令牌」后面；没有这一项时退回同级最大序号 +1
                var siblings = menus.Where(x => x.MstId == parent.Id).ToList();
                var anchorOrder = siblings
                    .Where(x => string.Equals(x.Code, "sys_api_token", StringComparison.OrdinalIgnoreCase))
                    .Select(x => (decimal?)x.OrderNo)
                    .FirstOrDefault();
                var orderNo = anchorOrder.HasValue
                    ? anchorOrder.Value + 0.5m
                    : siblings.Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = parent.Id,
                    Code = "sys_db_connection",
                    Name = "数据库连接",
                    Icon = "fa-solid fa-plug",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/db-connection",
                    Description = "维护本租户可用的数据库服务（连接串加密存储，不可回显）",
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
        /// 补建租户管理端「运维管理」分组，以及它下面的定时任务 / 任务执行日志 / 在线用户页签（老库升级用）。
        /// </summary>
        /// <remarks>
        /// 定时任务只配「Cron + 请求地址 + 参数 + 授权」，真正的触发在独立调度宿主 BaseCore.JobHost（同库直连）；
        /// 启停用的 SetStatus 不是标准动词，按钮权限一律由 <c>SystemPermissionSeeds</c> 显式给码。
        /// 老库里 sys_job 原先挂在「系统管理」下，这里一并改挂到运维管理。
        /// </remarks>
        private static int EnsureSysOpsMenu(ISqlSugarClient db, List<SysMenu> menus)
        {
            // 已初始化的租户以「系统管理」分组为锚点（每个租户各一行）
            var anchors = menus
                .Where(x => !x.IsDeleted && string.Equals(x.Code, "sys", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (anchors.Count == 0)
            {
                return 0;
            }

            var added = 0;
            var nextId = GetNextMenuId(db, "sys_menu");

            foreach (var anchor in anchors)
            {
                var tenantId = anchor.TenantId ?? string.Empty;

                // 1) 运维管理分组
                var ops = menus.FirstOrDefault(x => !x.IsDeleted
                                                   && string.Equals(x.Code, "sys_ops", StringComparison.OrdinalIgnoreCase)
                                                   && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (ops is null)
                {
                    ops = new SysMenu
                    {
                        Id = nextId++,
                        MstId = 0,
                        Code = "sys_ops",
                        Name = "运维管理",
                        Icon = "fa-solid fa-screwdriver-wrench",
                        Type = SysMenuEnum.Menu,
                        Path = "/ops",
                        Description = "定时任务、执行日志与在线用户",
                        IsVisible = true,
                        IsEnabled = true,
                        IsCustom = false,
                        OrderNo = 5,
                        CreatedId = 1,
                        TenantId = anchor.TenantId,
                        OrgId = 0,
                    };
                    db.Insertable(ops).ExecuteCommand();
                    menus.Add(ops);
                    added++;
                }

                // 2) 定时任务：已存在就确保挂在运维管理下、序号 1
                var job = menus.FirstOrDefault(x => !x.IsDeleted
                                                   && string.Equals(x.Code, "sys_job", StringComparison.OrdinalIgnoreCase)
                                                   && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (job is null)
                {
                    job = new SysMenu
                    {
                        Id = nextId++,
                        MstId = ops.Id,
                        Code = "sys_job",
                        Name = "定时任务",
                        Icon = "fa-solid fa-clock",
                        Type = SysMenuEnum.Tab,
                        Path = "/jobs",
                        AppCode = DBSeedService.JobHostAppCode,
                        Description = "维护接口级定时任务（Cron + 请求地址 + 参数 + 授权）",
                        IsVisible = true,
                        IsEnabled = true,
                        IsCustom = false,
                        OrderNo = 1,
                        CreatedId = 1,
                        TenantId = anchor.TenantId,
                        OrgId = 0,
                    };
                    db.Insertable(job).ExecuteCommand();
                    menus.Add(job);
                    added++;
                }
                else if (job.MstId != ops.Id || job.OrderNo != 1 || job.IsDeleted
                         || !string.Equals(job.AppCode, DBSeedService.JobHostAppCode, StringComparison.OrdinalIgnoreCase)
                         || !string.Equals(job.Path, "/jobs", StringComparison.OrdinalIgnoreCase))
                {
                    // 老库的 sys_job 指向内置 Blazor 页（/sys/job）、没挂应用；这里一并纠正成
                    // 「定时任务服务」应用的 /jobs，点菜单才会打开调度服务自己的界面。
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu
                        {
                            MstId = ops.Id,
                            OrderNo = 1,
                            IsDeleted = false,
                            IsEnabled = true,
                            Path = "/jobs",
                            AppCode = DBSeedService.JobHostAppCode
                        })
                        .Where(x => x.Id == job.Id)
                        .ExecuteCommand();
                    job.MstId = ops.Id;
                    job.OrderNo = 1;
                    job.IsDeleted = false;
                    job.Path = "/jobs";
                    job.AppCode = DBSeedService.JobHostAppCode;
                    added++;
                }

                // 3) 任务执行日志 + 4) 在线用户
                added += EnsureOpsTab(db, menus, ref nextId, ops.Id, anchor.TenantId, "sys_job_log", "任务执行日志",
                    "/sys/job-log", "fa-solid fa-list-check", "查看定时任务每次执行的结果", 2);
                added += EnsureOpsTab(db, menus, ref nextId, ops.Id, anchor.TenantId, "sys_online", "在线用户",
                    "/sys/online", "fa-solid fa-signal", "当前在线的用户与会话", 3);
            }

            return added;
        }

        /// <summary>
        /// 运维管理下补一个页签（已存在则改挂/校正序号，软删行复活）
        /// </summary>
        private static int EnsureOpsTab(ISqlSugarClient db, List<SysMenu> menus, ref decimal nextId,
            decimal mstId, string? tenantId, string code, string name, string path, string icon, string description, decimal orderNo)
        {
            var existed = menus.FirstOrDefault(x => !x.IsDeleted
                                                    && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)
                                                    && string.Equals(x.TenantId ?? string.Empty, tenantId ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            if (existed is not null)
            {
                if (existed.MstId == mstId && existed.OrderNo == orderNo)
                {
                    return 0;
                }

                db.Updateable<SysMenu>()
                    .SetColumns(x => new SysMenu { MstId = mstId, OrderNo = orderNo })
                    .Where(x => x.Id == existed.Id)
                    .ExecuteCommand();
                existed.MstId = mstId;
                existed.OrderNo = orderNo;
                return 1;
            }

            var row = new SysMenu
            {
                Id = nextId++,
                MstId = mstId,
                Code = code,
                Name = name,
                Icon = icon,
                Type = SysMenuEnum.Tab,
                Path = path,
                Description = description,
                IsVisible = true,
                IsEnabled = true,
                IsCustom = false,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = tenantId,
                OrgId = 0,
            };
            db.Insertable(row).ExecuteCommand();
            menus.Add(row);
            return 1;
        }

        /// <summary>
        /// 补建平台管理端「数据库连接」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        private static int EnsurePlatDbConnectionMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_db_connection", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_db_connection",
                Name = "数据库连接",
                Icon = "fa-solid fa-plug",
                Type = SysMenuEnum.Tab,
                Path = "/plat/db-connection",
                Description = "维护平台侧可连接的数据库服务（连接串加密存储，不可回显）",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = parent.TenantId,
                OrgId = 0,
            }).ExecuteCommand();

            return 1;
        }

        /// <summary>
        /// 补建 / 迁移租户管理端「流水号日志」页签（老库升级用：InitSysMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 生成流水号时服务层已经会写 SYS_NUMBER_LOG（RuleCode / StartNumber / EndNumber / Nums），
        /// 但一直没有界面入口，出问题只能查库。这里按「每个有日志分组的租户补一行」的既有做法补齐。
        /// 入口统一挂在「日志管理」分组（顶层 Code=log）下面，排在「操作日志」(1)、「令牌日志」(2) 之后，序号 3；
        /// 早期版本把它挂在「系统管理」里（同级「流水号规则」+0.5），老库升级时连父级一起挪过来。
        /// 按钮（查询 / 删除）由 <c>SystemPermissionSeeds</c> 里的 sys_number_log_list / sys_number_log_del 统一补，
        /// 按钮父级是页签本身，父级换了不用动按钮。
        /// </remarks>
        private static int EnsureSysNumberLogMenu(ISqlSugarClient db, List<SysMenu> menus)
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
                var existed = menus.FirstOrDefault(x => !x.IsDeleted
                                                        && string.Equals(x.Code, "sys_number_log", StringComparison.OrdinalIgnoreCase)
                                                        && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (existed is not null)
                {
                    // 老库：原来挂在「系统管理」下 8.5，一次性挪到日志分组第 3 位；已经是目标位置就不重复写库
                    if (existed.MstId != group.Id || existed.OrderNo != 3m)
                    {
                        db.Updateable<SysMenu>()
                          .SetColumns(x => new SysMenu { MstId = group.Id, OrderNo = 3m })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                        existed.MstId = group.Id;
                        existed.OrderNo = 3m;
                    }

                    continue;
                }

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = group.Id,
                    Code = "sys_number_log",
                    Name = "流水号日志",
                    Icon = "fa-solid fa-clock-rotate-left",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/number-log",
                    Description = "查看流水号生成日志",
                    IsVisible = true,
                    IsEnabled = true,
                    IsCustom = false,
                    OrderNo = 3m,
                    CreatedId = 1,
                    TenantId = group.TenantId,
                    OrgId = 0,
                };

                db.Insertable(row).ExecuteCommand();
                menus.Add(row);
                added++;
            }

            return added;
        }

        /// <summary>
        /// 补建平台管理端「应用配置」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// 平台菜单的「所属应用」下拉读的是平台作用域（PLATFORM）下的应用行，所以平台侧也要能维护。
        /// </summary>
        private static int EnsurePlatAppMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null)
            {
                return 0;
            }

            var existed = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_app", StringComparison.OrdinalIgnoreCase));
            // 排在「平台菜单」之后：两者是配套的（先配应用，再给菜单选所属应用）。
            // 撞号时退回「同级最大 + 1」：平台配置页签也是 4 号，硬排会产生同序的两个页签，展示顺序不稳定。
            var menuMenu = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_menu", StringComparison.OrdinalIgnoreCase));
            var maxOrder = menus.Where(x => x.MstId == parent.Id && x.Id != existed?.Id)
                                .Select(x => x.OrderNo).DefaultIfEmpty(0m).Max();
            var preferred = menuMenu is not null && menuMenu.MstId == parent.Id ? menuMenu.OrderNo + 1 : maxOrder + 1;
            var orderTaken = menus.Any(x => !x.IsDeleted && x.MstId == parent.Id && x.Id != existed?.Id && x.OrderNo == preferred);
            var orderNo = orderTaken ? maxOrder + 1 : preferred;

            if (existed is not null)
            {
                // 老库早期补种可能已经和同级页签撞号：发现就挪到末尾，挪一次就不再重复
                if (existed.OrderNo != orderNo && menus.Any(x => !x.IsDeleted && x.MstId == parent.Id && x.Id != existed.Id && x.OrderNo == existed.OrderNo))
                {
                    db.Updateable<PlatMenu>()
                      .SetColumns(x => new PlatMenu { OrderNo = orderNo })
                      .Where(x => x.Id == existed.Id)
                      .ExecuteCommand();
                }

                return 0;
            }

            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_app",
                Name = "应用配置",
                Icon = "fa-solid fa-layer-group",
                Type = SysMenuEnum.Tab,
                Path = "/plat/app",
                Description = "维护平台前端服务（内部/外部），供平台菜单选择所属应用",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = parent.TenantId,
                OrgId = 0,
            }).ExecuteCommand();

            return 1;
        }

        /// <summary>
        /// 补建平台管理端「接口令牌」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 平台原来只有「平台令牌日志」，没有维护平台 API Token 的入口（租户侧在「系统管理 → 接口令牌」）。
        /// 这里补一个页签 <c>plat_api_token</c>（/plat/api-token），按钮权限码 <c>plat_api_token:list/add/upd/del/regenerate</c>
        /// 由 <see cref="PlatformPermissionSeeds"/> 统一补齐。
        /// </remarks>
        private static int EnsurePlatApiTokenMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_api_token", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_api_token",
                Name = "接口令牌",
                Icon = "fa-solid fa-key",
                Type = SysMenuEnum.Tab,
                Path = "/plat/api-token",
                Description = "维护平台侧对接方令牌（只能授权平台接口）",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = parent.TenantId,
                OrgId = 0,
            }).ExecuteCommand();

            return 1;
        }

        /// <summary>
        /// 补建平台管理端「平台操作日志」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        private static int EnsurePlatOperationLogMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_operation_log", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_operation_log",
                Name = "平台操作日志",
                Icon = "fa-solid fa-clipboard-list",
                Type = SysMenuEnum.Tab,
                Path = "/plat/operation-log",
                Description = "查看平台管理端的操作日志",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = parent.TenantId,
                OrgId = 0,
            }).ExecuteCommand();

            return 1;
        }

        /// <summary>
        /// 把平台「日志管理」整理成分组：下面是「平台操作日志」和「平台令牌日志」（老库升级用）。
        /// </summary>
        /// <remarks>
        /// 平台原来只有「平台管理 → 平台操作日志」一个入口，外部令牌调平台接口的日志没地方看。
        /// 现在新增顶层「日志管理」分组（排在「平台管理」后面），把平台操作日志挪进去，
        /// 再加一个「平台令牌日志」页签（/plat/log-api），按钮权限码是 plat_api_log:list/del。
        /// </remarks>
        private static int EnsurePlatLogGroupMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var added = 0;

            var group = menus.FirstOrDefault(x => !x.IsDeleted
                                                 && x.MstId == 0
                                                 && string.Equals(x.Code, "plat_log", StringComparison.OrdinalIgnoreCase));
            if (group is null)
            {
                group = new PlatMenu
                {
                    Id = GetNextMenuId(db, "plat_menu"),
                    MstId = 0,
                    Code = "plat_log",
                    Name = "日志管理",
                    Icon = "fa-solid fa-clipboard-list",
                    Type = SysMenuEnum.Menu,
                    IsVisible = true,
                    IsEnabled = true,
                    OrderNo = 3m,
                    CreatedId = 1,
                    TenantId = "PLATFORM",
                    OrgId = 0,
                };
                db.Insertable(group).ExecuteCommand();
                menus.Add(group);
                added++;
            }

            var operation = menus.FirstOrDefault(x => !x.IsDeleted
                                                     && string.Equals(x.Code, "plat_operation_log", StringComparison.OrdinalIgnoreCase));
            if (operation is not null && (operation.MstId != group.Id || operation.OrderNo != 1m))
            {
                db.Updateable<PlatMenu>()
                  .SetColumns(x => new PlatMenu { MstId = group.Id, OrderNo = 1m })
                  .Where(x => x.Id == operation.Id)
                  .ExecuteCommand();
                operation.MstId = group.Id;
                operation.OrderNo = 1m;
            }

            var tokenLog = menus.FirstOrDefault(x => !x.IsDeleted
                                                     && string.Equals(x.Code, "plat_api_log", StringComparison.OrdinalIgnoreCase));
            if (tokenLog is null)
            {
                db.Insertable(new PlatMenu
                {
                    Id = GetNextMenuId(db, "plat_menu"),
                    MstId = group.Id,
                    Code = "plat_api_log",
                    Name = "平台令牌日志",
                    Icon = "fa-solid fa-receipt",
                    Type = SysMenuEnum.Tab,
                    Path = "/plat/log-api",
                    Description = "外部系统用 API Token 调用平台接口的访问日志",
                    IsVisible = true,
                    IsEnabled = true,
                    OrderNo = 2m,
                    CreatedId = 1,
                    TenantId = "PLATFORM",
                    OrgId = 0,
                }).ExecuteCommand();
                added++;
            }
            else if (tokenLog.MstId != group.Id || tokenLog.OrderNo != 2m)
            {
                db.Updateable<PlatMenu>()
                  .SetColumns(x => new PlatMenu { MstId = group.Id, OrderNo = 2m })
                  .Where(x => x.Id == tokenLog.Id)
                  .ExecuteCommand();
            }

            return added;
        }

        /// <summary>下一个可用主键：补种行取「当前最大值 + 1」，不用雪花，便于排查与稳定重跑。</summary>
        private static decimal GetNextMenuId(ISqlSugarClient db, string table)
            => db.Ado.SqlQuerySingle<decimal>($"select coalesce(max(id), 0) from {table}") + 1;

        /// <summary>
        /// 初始化菜单显示项配置（页签的表格列定义）
        /// </summary>
        public static List<SysMenuConfig> InitSysMenuConfig()
        {
            var configs = new List<SysMenuConfig>();

            // ===== 用户管理（Id=2）的显示项 =====
            configs.AddRange(new[]
            {
                new SysMenuConfig { Id = 1, MstId = 2, FieldName = "UserCode", DisplayName = "用户编码", FieldType = "string", ColumnWidth = "130px", IsRequired = true, IsVisible = true, OrderNo = 1, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 2, MstId = 2, FieldName = "UserName", DisplayName = "用户名", FieldType = "string", ColumnWidth = "130px", IsRequired = true, IsVisible = true, OrderNo = 2, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 3, MstId = 2, FieldName = "NickName", DisplayName = "昵称", FieldType = "string", ColumnWidth = "120px", IsRequired = true, IsVisible = true, OrderNo = 3, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 4, MstId = 2, FieldName = "Email", DisplayName = "邮箱", FieldType = "string", ColumnWidth = "200px", IsRequired = false, IsVisible = true, OrderNo = 4, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 5, MstId = 2, FieldName = "Phone", DisplayName = "电话", FieldType = "string", ColumnWidth = "140px", IsRequired = false, IsVisible = true, OrderNo = 5, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 6, MstId = 2, FieldName = "Status", DisplayName = "状态", FieldType = "enum", ColumnWidth = "80px", IsRequired = false, IsVisible = true, OrderNo = 6, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 7, MstId = 2, FieldName = "CreatedTime", DisplayName = "创建时间", FieldType = "datetime", ColumnWidth = "160px", IsRequired = false, IsVisible = true, OrderNo = 7, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
            });

            return configs;
        }

    }
}