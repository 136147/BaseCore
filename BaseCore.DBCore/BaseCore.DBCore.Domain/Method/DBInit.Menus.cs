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
        /// 历史上前缀太长时（SYS_MENU.Code 曾是 varchar(20)）要显式给 Code，否则插入会报
        /// `22001: value too long for type character varying(20)`；现在列宽已放到 50，这种写法保留是为了
        /// 兼容既有数据与「短码更清爽」的既有约定（老库里的按钮 Code 仍是短码，不要随意改名）。
        /// </summary>
        private sealed record PermissionMenuSeed(string ParentCode, string Prefix, string Suffix, string Name, string? Code = null);

        /// <summary>菜单编号列长度上限（SYS_MENU.Code / PLAT_MENU.Code 都是 varchar(50)）。</summary>
        private const int MenuCodeMaxLength = 50;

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
            // 编号列已加宽到 varchar(50)：按钮编号一律由「权限码前缀 + 动作」拼出来
            // （等于把权限码的冒号换成下划线），不再为了长度手写短编号。
            new("sys_import_config", "sys_import_config", "list", "查询"),
            new("sys_import_config", "sys_import_config", "add", "新增"),
            new("sys_import_config", "sys_import_config", "upd", "修改"),
            new("sys_import_config", "sys_import_config", "del", "删除"),
            new("sys_import_config", "sys_import_config", "template", "下载模板"),
            // 通用导入导出（UiDataTransfer.Export / Import）服务端真正校验的是这两个码：
            // 各页面自己的「导出 / 导入」按钮按 {页面前缀}:export|import 单独控制，这两个只是闸门，
            // 页面上没有对应按钮 —— 属于「隐藏按钮」：菜单管理里能看见、角色授权里能勾。
            new("sys_import_config", "sys_import_config", "export", "导出"),
            new("sys_import_config", "sys_import_config", "import", "导入"),
            new("sys_tenant_config", "sys_tenant_config", "list", "查询"),
            new("sys_tenant_config", "sys_tenant_config", "upd", "修改"),
            new("sys_user", "sys_user", "template", "下载模板"),
            new("sys_user", "sys_user", "export", "导出"),
            new("sys_user", "sys_user", "import", "导入"),
            new("sys_param", "sys_param", "template", "下载模板"),
            new("sys_param", "sys_param", "export", "导出"),
            new("sys_param", "sys_param", "import", "导入"),
            // 租户菜单页也有导入导出（TreeDetailPanel/EntityCrud 传了 TransferCode=sys_menu），
            // 但 sys_menu 原本只有 查询/新增/修改/删除，所以这三个按钮一直是“默认可见”。
            new("sys_menu", "sys_menu", "template", "下载模板"),
            new("sys_menu", "sys_menu", "export", "导出"),
            new("sys_menu", "sys_menu", "import", "导入"),
            // 菜单「启用/停用」是独立按钮动作（与查询/新增/修改/删除分开授权），
            // 状态变更由 SysMenu.SetStatus 显式接口触发，权限码必须单独登记。
            new("sys_menu", "sys_menu", "setstatus", "启用/停用"),
            // 编号规则页的行内「预览」「生成」是纯业务动作，走的是自定义接口动作名（不是 list/add），
            // 权限码必须显式声明，否则授权弹窗里根本勾不到。
            new("sys_number_rule", "sys_number_rule", "preview", "预览号码"),
            new("sys_number_rule", "sys_number_rule", "generate", "生成号码"),
            // 租户管理端「操作日志」页：只读查询 + 清理历史日志（写入由全局操作日志过滤器完成，页面没有新增/修改）。
            // 编号/权限码都按控制器口径 sys_operation_log:*（历史上的短编码 sys_op_log 已由幂等迁移改名）。
            new("sys_operation_log", "sys_operation_log", "list", "查询"),
            new("sys_operation_log", "sys_operation_log", "del", "删除"),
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
            // 重新生成：编号按规范拼成 sys_api_token_regenerate（编号列已加宽到 50，不再需要短编号），
            // 权限码仍是 sys_api_token:regenerate（按 PermissionCode 判定）。
            new("sys_api_token", "sys_api_token", "regenerate", "重新生成"),
            // 租户管理端「数据库连接」页：连接串加密存储，页面只做常规增删改查。
            new("sys_db_connection", "sys_db_connection", "list", "查询"),
            new("sys_db_connection", "sys_db_connection", "add", "新增"),
            new("sys_db_connection", "sys_db_connection", "upd", "修改"),
            new("sys_db_connection", "sys_db_connection", "del", "删除"),
            new("sys_db_connection", "sys_db_connection", "test", "测试连接"),
            // 租户管理端「定时任务」页：配置 + 启停（启停动作名是 SetStatus，权限码约定会映射到 upd，
            // 但页面把「启停」当独立按钮展示，所以单独给一条 setstatus 码，方便按角色细粒度授权）。
            new("sys_job", "sys_job", "list", "查询"),
            new("sys_job", "sys_job", "add", "新增"),
            new("sys_job", "sys_job", "upd", "修改"),
            new("sys_job", "sys_job", "del", "删除"),
            new("sys_job", "sys_job", "setstatus", "启用/停用"),
            // 运维管理 → 任务执行日志：只读，所以只有一条查询码
            new("sys_job_log", "sys_job_log", "list", "查询"),
            // 运维管理 → 打印模板：后台网格维护元数据（正文 .rtpf 在打印服务的设计器里改），四个常规按钮。
            new("sys_print_template", "sys_print_template", "list", "查询"),
            new("sys_print_template", "sys_print_template", "add", "新增"),
            new("sys_print_template", "sys_print_template", "upd", "修改"),
            new("sys_print_template", "sys_print_template", "del", "删除"),
            // 日志管理 → 打印日志：只读一页，权限码按控制器口径 print_log:list
            new("sys_print_log", "print_log", "list", "查询"),
            // 运维管理 → 在线用户（UiOnlineUserController）：查询与「强制下线」分成两个按钮，
            // 页面上没有常驻按钮（下线是行内操作），同样是「隐藏按钮」——可授权、不渲染。
            new("sys_online", "ui_online_user", "list", "查询"),
            new("sys_online", "ui_online_user", "kick", "强制下线"),
            // 垃圾站（UiRecycleController）：入口跟着每个网格/树页面走，不适合按页面建页签，
            // 这批按钮统一挂到「系统配置」页签下充当权限码载体：菜单管理里可见、角色授权可勾，
            // 页面上的「垃圾站」入口改为按 ui_recycle:list 显隐（超管直通）。
            new("sys_config", "ui_recycle", "status", "垃圾站状态"),
            new("sys_config", "ui_recycle", "list", "垃圾站查询"),
            new("sys_config", "ui_recycle", "restore", "恢复数据"),
            new("sys_config", "ui_recycle", "purge", "永久删除"),
            new("sys_config", "ui_recycle", "setenabled", "垃圾站开关"),
            new("sys_config", "ui_recycle", "export", "导出"),
            // 主子表 / 左树的子控制器：权限码按控制器名推导（sys_param_type:* 这类），
            // 接口是页面的数据来源（数据字典左树与所有 dict: 下拉走 SysParamType，
            // 导入配置的明细网格走 SysImportConfigField），但页面上没有对应按钮控件。
            // 只补码不补按钮的话，非超管点开「数据字典 / 导入配置」就会被 403 挡在接口层
            // （前端按钮显隐用的是父页权限码，所以界面看起来一切正常，点下去才报错）。
            // 这里补成「隐藏按钮」：菜单管理里看得见、角色授权里勾得着，页面不渲染。
            new("sys_param", "sys_param_type", "list", "字典类型查询"),
            new("sys_param", "sys_param_type", "add", "字典类型新增"),
            new("sys_param", "sys_param_type", "upd", "字典类型修改"),
            new("sys_param", "sys_param_type", "del", "字典类型删除"),
            new("sys_import_config", "sys_import_config_field", "list", "导入字段查询"),
            new("sys_import_config", "sys_import_config_field", "add", "导入字段新增"),
            new("sys_import_config", "sys_import_config_field", "upd", "导入字段修改"),
            new("sys_import_config", "sys_import_config_field", "del", "导入字段删除"),
            // 报表管理（页签由 DBSeedService.EnsureReportMenus 建，本段只登记按钮）。
            // run / publish / unpublish / export 都是自定义接口动作名，必须单独授权。
            new("sys_report", "sys_report", "list", "查询"),
            new("sys_report", "sys_report", "add", "新增"),
            new("sys_report", "sys_report", "upd", "修改"),
            new("sys_report", "sys_report", "del", "删除"),
            new("sys_report", "sys_report", "run", "运行"),
            new("sys_report", "sys_report", "publish", "发布到菜单"),
            new("sys_report", "sys_report", "unpublish", "取消发布"),
            new("sys_report", "sys_report", "export", "导出"),
            // 报表组件库：看板设计器「我的组件」的增删改查（组件管理做在报表工作台里，不单独建页签）。
            new("sys_report", "sys_report_component", "list", "组件查询"),
            new("sys_report", "sys_report_component", "add", "组件新增"),
            new("sys_report", "sys_report_component", "upd", "组件修改"),
            new("sys_report", "sys_report_component", "del", "组件删除"),
            // 报表数据集：本地库 SQL / 外部库 SQL / HTTP 接口三种来源，试跑是独立动作。
            new("sys_report_dataset", "sys_report_dataset", "list", "查询"),
            new("sys_report_dataset", "sys_report_dataset", "add", "新增"),
            new("sys_report_dataset", "sys_report_dataset", "upd", "修改"),
            new("sys_report_dataset", "sys_report_dataset", "del", "删除"),
            new("sys_report_dataset", "sys_report_dataset", "test", "试运行"),
            // 报表订阅：按 Cron 生成快照；Run / Logs / Download 都是自定义动作名。
            new("sys_report_subscription", "sys_report_subscription", "list", "查询"),
            new("sys_report_subscription", "sys_report_subscription", "add", "新增"),
            new("sys_report_subscription", "sys_report_subscription", "upd", "修改"),
            new("sys_report_subscription", "sys_report_subscription", "del", "删除"),
            new("sys_report_subscription", "sys_report_subscription", "run", "立即运行"),
        };

        /// <summary>平台侧（PLAT_MENU）需要补齐的按钮权限。</summary>
        private static readonly PermissionMenuSeed[] PlatformPermissionSeeds =
        {
            new("plat_tenant_list", "plat_tenant", "add", "新增"),
            new("plat_tenant_list", "plat_tenant", "upd", "修改"),
            new("plat_tenant_list", "plat_tenant", "del", "删除"),
            // 状态弹窗（租户列表 / 租户审核共用 TenantStatusActions）按页签分工：
            // 列表页负责生命周期（禁用 / 启用 / 改有效期），审核页只负责审核（通过 / 驳回）。
            new("plat_tenant_list", "plat_tenant", "expire", "修改有效期"),
            new("plat_tenant_audit", "plat_tenant", "reject", "驳回"),
            // 平台配置页三处写操作各自成码，避免“能进页面就能改品牌/关验证码”这种越权。
            new("plat_config", "plat_config", "brand", "界面品牌"),
            new("plat_config", "plat_config", "login_captcha", "登录验证码"),
            new("plat_config", "plat_config", "single_login", "单点登录"),
            // AI 助手：平台配置页「AI 助手」卡与 UiAiController 的设置类动作
            //（LoadSettings/SaveSettings/ClearApiKey/Test）都落到这一个码上；
            // 右下角宠物的对话动作是登录即用的自服务（JwtHandler.SelfServiceActions）。
            new("plat_config", "plat_config", "ai", "AI 助手"),
            // Elasticsearch 运维卡（同一个「平台配置」页签）：状态/测试连接/建索引/检索各自成码，
            // 建索引算运维写操作，不给只读账号。
            new("plat_config", "ui_elasticsearch", "settings", "ES 设置"),
            new("plat_config", "ui_elasticsearch", "save", "保存 ES 设置"),
            new("plat_config", "ui_elasticsearch", "status", "ES 状态"),
            new("plat_config", "ui_elasticsearch", "test", "测试连接"),
            new("plat_config", "ui_elasticsearch", "ensure_index", "建立索引"),
            new("plat_config", "ui_elasticsearch", "search", "检索"),
            // 平台管理端「平台操作日志」页：只读查询 + 清理历史日志（权限码按控制器口径 plat_operation_log:*）。
            new("plat_operation_log", "plat_operation_log", "list", "查询"),
            new("plat_operation_log", "plat_operation_log", "del", "删除"),
            // 平台「日志管理」分组下的「平台令牌日志」（权限码 plat_api_access_log:*，与 PlatApiAccessLogController 一致）
            new("plat_api_log", "plat_api_access_log", "list", "查询"),
            new("plat_api_log", "plat_api_access_log", "del", "删除"),
            // 平台「日志管理 → 流水号日志」页：只显示平台自己（TenantId = PLATFORM）的取号记录。
            // 平台页用独立控制器 PlatNumberLog（权限码 plat_number_log:*），与租户/模板租户的
            // sys_number_log:* 分开授权——同一条流水号日志，平台只该看平台生成的那些。
            new("plat_number_log", "plat_number_log", "list", "查询"),
            new("plat_number_log", "plat_number_log", "del", "删除"),
            // 平台管理 → 流水号规则：维护平台自己（TenantId = PLATFORM）的号码规则（平台侧取号场景，
            // 如平台接口令牌编码）。独立控制器 PlatNumberRule，权限码 plat_number_rule:*；
            // 「基础数据 → 流水号规则」维护的是模板租户 BASEDATA 的规则（sys_number_rule:*），两码分开授。
            new("plat_number_rule", "plat_number_rule", "list", "查询"),
            new("plat_number_rule", "plat_number_rule", "add", "新增"),
            new("plat_number_rule", "plat_number_rule", "upd", "修改"),
            new("plat_number_rule", "plat_number_rule", "del", "删除"),
            new("plat_number_rule", "plat_number_rule", "preview", "预览号码"),
            new("plat_number_rule", "plat_number_rule", "generate", "生成号码"),
            // 平台管理端「应用配置」页：平台菜单的「所属应用」从这里维护。
            // 平台与租户共用 SysApp 控制器，权限码统一 sys_app:*，不再有 plat_app 别名。
            new("plat_app", "sys_app", "list", "查询"),
            new("plat_app", "sys_app", "add", "新增"),
            new("plat_app", "sys_app", "upd", "修改"),
            new("plat_app", "sys_app", "del", "删除"),
            // 平台管理端「接口令牌」页：平台侧对接方的 API Token（只能授权平台接口 Plat*）。
            new("plat_api_token", "plat_api_token", "list", "查询"),
            new("plat_api_token", "plat_api_token", "add", "新增"),
            new("plat_api_token", "plat_api_token", "upd", "修改"),
            new("plat_api_token", "plat_api_token", "del", "删除"),
            new("plat_api_token", "plat_api_token", "regenerate", "重新生成"),
            // 平台管理端「数据库连接」页（平台自己的连接清单，与租户/模板互不可见）。
            // 页签挂在「运维管理 → 数据库连接」（plat_basedata_db）上：平台管理下的同名页签 plat_db_connection 已下线。
            // 平台与租户共用 SysDbConnection 控制器，权限码统一 sys_db_connection:*（test 是平台页独有按钮）。
            new("plat_basedata_db", "sys_db_connection", "list", "查询"),
            new("plat_basedata_db", "sys_db_connection", "add", "新增"),
            new("plat_basedata_db", "sys_db_connection", "upd", "修改"),
            new("plat_basedata_db", "sys_db_connection", "del", "删除"),
            new("plat_basedata_db", "sys_db_connection", "test", "测试连接"),
            // 平台「运维管理」：定时任务与执行日志都是跨租户只读视图（改任务在租户后台各自维护）
            new("plat_ops_job", "plat_job", "list", "查询"),
            new("plat_ops_job_log", "plat_job_log", "list", "查询"),
            // 平台管理 → 联表查询演示：只读样板页（演示列设置如何配置接口返回的联表字段）
            new("plat_join_demo", "ui_join_demo", "list", "查询"),
            // 平台菜单页的「启用/停用」独立按钮动作（PlatMenu.SetStatus），默认编号正好 19 字符。
            new("plat_menu", "plat_menu", "setstatus", "启用/停用"),
            // 平台侧在线用户（同一个 UiOnlineUserController，权限码与租户侧一致 ui_online_user:*）
            new("plat_ops_online", "ui_online_user", "list", "查询"),
            new("plat_ops_online", "ui_online_user", "kick", "强制下线"),
            // 设备单点登录：UiDeviceSingleLogin.Save 当前映射到 plat_config:device_single_login，
            // 原先没有按钮承载，平台配置页这颗开关只有超管能改。
            new("plat_config", "plat_config", "device_single_login", "设备单点登录"),
            // 平台页面同样能开垃圾站：与租户侧同一批码，挂在「平台配置」页签下
            new("plat_config", "ui_recycle", "status", "垃圾站状态"),
            new("plat_config", "ui_recycle", "list", "垃圾站查询"),
            new("plat_config", "ui_recycle", "restore", "恢复数据"),
            new("plat_config", "ui_recycle", "purge", "永久删除"),
            new("plat_config", "ui_recycle", "setenabled", "垃圾站开关"),
            new("plat_config", "ui_recycle", "export", "导出"),

            // ── 平台「基础数据」9 个页签的按钮（维护的是模板租户 BASEDATA 的数据）──
            // 这些页面复用租户侧的 Sys* 控制器（身份靠请求头 X-Act-Tenant 切到模板租户），
            // 所以权限码就是 sys_*:*，不是 plat_*。补齐前这 9 个页签下面一行按钮都没有：
            // 「平台角色 → 角色授权」弹窗里勾不到任何操作，非超管的平台账号点进页面全是 403。
            // 注意本方法按 PermissionCode 全局查重（一个权限码只建一行），所以：
            //   · 「基础数据 → 应用配置」不用再登记 sys_app:*（已挂在「平台管理 → 应用配置」plat_app 上）；
            //   · 垃圾站 ui_recycle:* 已挂在「平台配置」plat_config 上，这里不重复。
            new("plat_basedata_config", "sys_config", "list", "查询"),
            new("plat_basedata_config", "sys_config", "add", "新增"),
            new("plat_basedata_config", "sys_config", "upd", "修改"),
            new("plat_basedata_config", "sys_config", "del", "删除"),
            new("plat_basedata_tenant_config", "sys_tenant_config", "list", "查询"),
            new("plat_basedata_tenant_config", "sys_tenant_config", "upd", "修改"),
            new("plat_basedata_param", "sys_param", "list", "查询"),
            new("plat_basedata_param", "sys_param", "add", "新增"),
            new("plat_basedata_param", "sys_param", "upd", "修改"),
            new("plat_basedata_param", "sys_param", "del", "删除"),
            new("plat_basedata_param", "sys_param", "template", "下载模板"),
            new("plat_basedata_param", "sys_param", "export", "导出"),
            new("plat_basedata_param", "sys_param", "import", "导入"),
            new("plat_basedata_import", "sys_import_config", "list", "查询"),
            new("plat_basedata_import", "sys_import_config", "add", "新增"),
            new("plat_basedata_import", "sys_import_config", "upd", "修改"),
            new("plat_basedata_import", "sys_import_config", "del", "删除"),
            new("plat_basedata_import", "sys_import_config", "template", "下载模板"),
            new("plat_basedata_import", "sys_import_config", "export", "导出"),
            new("plat_basedata_import", "sys_import_config", "import", "导入"),
            new("plat_basedata_menu", "sys_menu", "list", "查询"),
            new("plat_basedata_menu", "sys_menu", "add", "新增"),
            new("plat_basedata_menu", "sys_menu", "upd", "修改"),
            new("plat_basedata_menu", "sys_menu", "del", "删除"),
            new("plat_basedata_menu", "sys_menu", "template", "下载模板"),
            new("plat_basedata_menu", "sys_menu", "export", "导出"),
            new("plat_basedata_menu", "sys_menu", "import", "导入"),
            new("plat_basedata_menu", "sys_menu", "setstatus", "启用/停用"),
            new("plat_basedata_role", "sys_role", "list", "查询"),
            new("plat_basedata_role", "sys_role", "add", "新增"),
            new("plat_basedata_role", "sys_role", "upd", "修改"),
            new("plat_basedata_role", "sys_role", "del", "删除"),
            new("plat_basedata_number", "sys_number_rule", "list", "查询"),
            new("plat_basedata_number", "sys_number_rule", "add", "新增"),
            new("plat_basedata_number", "sys_number_rule", "upd", "修改"),
            new("plat_basedata_number", "sys_number_rule", "del", "删除"),
            new("plat_basedata_number", "sys_number_rule", "preview", "预览号码"),
            new("plat_basedata_number", "sys_number_rule", "generate", "生成号码"),
            // 组织管理：模板租户的 SysOrg（新增/修改/删除/查询），与租户侧 sys_org:* 同一批码
            new("plat_bd_org", "sys_org", "list", "查询"),
            new("plat_bd_org", "sys_org", "add", "新增"),
            new("plat_bd_org", "sys_org", "upd", "修改"),
            new("plat_bd_org", "sys_org", "del", "删除"),
            // 平台侧同一批子控制器：平台「基础数据 → 数据字典」页的左树是 SysParamType、
            // 「基础数据 → 导入配置」的明细网格是 SysImportConfigField，权限码与租户侧同码（sys_*:*）。
            // 平台角色按 PLAT_MENU 的按钮授权，所以平台这边也要有承载行，否则非超管平台账号进页面 403。
            new("plat_basedata_param", "sys_param_type", "list", "字典类型查询"),
            new("plat_basedata_param", "sys_param_type", "add", "字典类型新增"),
            new("plat_basedata_param", "sys_param_type", "upd", "字典类型修改"),
            new("plat_basedata_param", "sys_param_type", "del", "字典类型删除"),
            new("plat_basedata_import", "sys_import_config_field", "list", "导入字段查询"),
            new("plat_basedata_import", "sys_import_config_field", "add", "导入字段新增"),
            new("plat_basedata_import", "sys_import_config_field", "upd", "导入字段修改"),
            new("plat_basedata_import", "sys_import_config_field", "del", "导入字段删除"),
            // 平台「报表管理 / 报表数据集」：与租户侧同一批控制器、同一批权限码（sys_report*:*），
            // 平台角色按 PLAT_MENU 上的承载行授权；跨租户汇总是平台独有的独立动作码。
            new("plat_report", "sys_report", "list", "查询"),
            new("plat_report", "sys_report", "add", "新增"),
            new("plat_report", "sys_report", "upd", "修改"),
            new("plat_report", "sys_report", "del", "删除"),
            new("plat_report", "sys_report", "run", "运行"),
            new("plat_report", "sys_report", "publish", "发布到菜单"),
            new("plat_report", "sys_report", "unpublish", "取消发布"),
            new("plat_report", "sys_report", "export", "导出"),
            new("plat_report", "plat_report", "cross_tenant", "跨租户汇总"),
            // 平台侧「报表组件库」按钮（组件管理在报表工作台里，权限码与租户侧同一个）。
            new("plat_report", "sys_report_component", "list", "组件查询"),
            new("plat_report", "sys_report_component", "add", "组件新增"),
            new("plat_report", "sys_report_component", "upd", "组件修改"),
            new("plat_report", "sys_report_component", "del", "组件删除"),
            new("plat_report_dataset", "sys_report_dataset", "list", "查询"),
            new("plat_report_dataset", "sys_report_dataset", "add", "新增"),
            new("plat_report_dataset", "sys_report_dataset", "upd", "修改"),
            new("plat_report_dataset", "sys_report_dataset", "del", "删除"),
            new("plat_report_dataset", "sys_report_dataset", "test", "试运行"),
            new("plat_report_subscription", "sys_report_subscription", "list", "查询"),
            new("plat_report_subscription", "sys_report_subscription", "add", "新增"),
            new("plat_report_subscription", "sys_report_subscription", "upd", "修改"),
            new("plat_report_subscription", "sys_report_subscription", "del", "删除"),
            new("plat_report_subscription", "sys_report_subscription", "run", "立即运行"),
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
            ("bizModule", "业务模块"),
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
            // 打印日志：挂在「日志管理」（log）分组下；打印服务自己已从这里独立出去，
            // 老的「运维管理 → 打印服务 / 打印模板」两个页签在这里一并退役。
            added += EnsureSysPrintLogMenu(db, menus);
            added += RetirePrintServiceMenus(db, menus);
            // 运维管理分组（定时任务 / 任务执行日志 / 在线用户）：建分组，顺带把 sys_job 从「系统管理」改挂过去
            added += EnsureSysOpsMenu(db, menus);
            var nextId = GetNextMenuId(db, "sys_menu");

            foreach (var seed in SystemPermissionSeeds)
            {
                var permissionCode = seed.Prefix + ":" + seed.Suffix;

                // 编号列现在 50 字符：超长说明这条种子前缀拼得太长，跳过并记日志，别让整段补齐被打断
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

                        // 编号不是规范编号（历史手写行，如 ui_recycle 对应 ui_recycle:status）时归一，
                        // 否则那行可能被人工关成「不可见」（界面上没入口）或「停用」（接口 403），
                        // 而种子要的是「界面上没有入口、但权限码照常可授权」的真实按钮。
                        added += NormalizeLegacyPermissionButton(db, menus, existed, menuCode, permissionCode, tenantId);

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
                        // 「是否可见」只是界面显示开关：敏感按钮（删除日志等）出厂就不画入口，
                        // 但权限码照常可授权、接口照常可调（见 MenuButtonDefaults）。
                        IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode),
                        // 查询类按钮固定不记操作日志（规则见 MenuLogRules）：list 动作本来就不落日志，
                        // 开关开着只会误导。
                        IsLogOperation = MenuLogRules.ShouldLog(permissionCode),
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
        /// 旧按钮行的编号不是规范编号时的归一（系统菜单）：规范编号那行不存在就原地改名（保留 Id，角色授权继续有效）
        /// 并打开可见/启用；已存在规范编号行则把这条旧行软删。
        /// </summary>
        /// <remarks>
        /// <para>两个开关分工：<c>IsEnabled=false</c> 是功能开关（接口 403，见 <c>ButtonVisibilityFilter</c>），
        /// <c>IsVisible=false</c> 只是界面上不画入口。历史手写行两种误配都出现过（如 <c>ui_recycle</c> 挂着
        /// <c>ui_recycle:status</c> 又被关成不可见），一旦与规范行同码，界面上入口会互相带偏；
        /// 所以补齐种子时顺手归一，而不是留给人手工清库。</para>
        /// </remarks>
        /// <returns>实际改动的行数（0 或 1）</returns>
        private static int NormalizeLegacyPermissionButton(ISqlSugarClient db, List<SysMenu> menus, SysMenu existed,
            string menuCode, string permissionCode, string tenantId)
        {
            if (string.Equals(existed.Code, menuCode, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var canonical = menus.FirstOrDefault(x => !x.IsDeleted
                                                      && string.Equals(x.Code, menuCode, StringComparison.OrdinalIgnoreCase)
                                                      && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
            if (canonical is not null)
            {
                // 两条都可见：授权树里同一个权限码会出现两行，交给 DBInit.Schema 的重复按钮合并处理。
                if (existed.IsVisible)
                {
                    return 0;
                }

                existed.IsDeleted = true;
                db.Updateable(existed).ExecuteCommand();
                LogSaveHelper.LogSysData($"软删权限码 {permissionCode} 的旧按钮行 {existed.Code}（编号不规范且不可见，重复行会带偏界面入口）", "DBInit");
                return 1;
            }

            var oldCode = existed.Code;
            existed.Code = menuCode;
            existed.IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode);
            existed.IsEnabled = true;
            existed.IsLogOperation = MenuLogRules.ShouldLog(permissionCode);
            db.Updateable(existed).ExecuteCommand();
            LogSaveHelper.LogSysData($"按钮编号归一：{permissionCode} 的旧编号 {oldCode} → {menuCode}（可见开关按 MenuButtonDefaults 复位）", "DBInit");
            return 1;
        }

        /// <summary>
        /// 旧按钮行的编号不是规范编号时的归一（平台菜单），规则与 <see cref="NormalizeLegacyPermissionButton"/> 相同。
        /// </summary>
        private static int NormalizeLegacyPlatButton(ISqlSugarClient db, List<PlatMenu> menus, PlatMenu existed,
            string menuCode, string permissionCode)
        {
            if (string.Equals(existed.Code, menuCode, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var canonical = menus.FirstOrDefault(x => !x.IsDeleted
                                                      && string.Equals(x.Code, menuCode, StringComparison.OrdinalIgnoreCase));
            if (canonical is not null)
            {
                if (existed.IsVisible)
                {
                    return 0;
                }

                existed.IsDeleted = true;
                db.Updateable(existed).ExecuteCommand();
                LogSaveHelper.LogSysData($"软删平台权限码 {permissionCode} 的旧按钮行 {existed.Code}（编号不规范且不可见，重复行会带偏界面入口）", "DBInit");
                return 1;
            }

            var oldCode = existed.Code;
            existed.Code = menuCode;
            existed.IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode);
            existed.IsEnabled = true;
            existed.IsLogOperation = MenuLogRules.ShouldLog(permissionCode);
            db.Updateable(existed).ExecuteCommand();
            LogSaveHelper.LogSysData($"平台按钮编号归一：{permissionCode} 的旧编号 {oldCode} → {menuCode}（可见开关按 MenuButtonDefaults 复位、启用打开）", "DBInit");
            return 1;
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
                        + EnsurePlatLogGroupMenu(db) + EnsurePlatApiTokenMenu(db)
                        + EnsurePlatJoinDemoMenu(db) + EnsurePlatNumberRuleMenu(db)
                        + EnsurePlatNumberLogMenu(db);
            var menus = db.Queryable<PlatMenu>().ToList();
            var nextId = GetNextMenuId(db, "plat_menu");

            foreach (var seed in PlatformPermissionSeeds)
            {
                var permissionCode = seed.Prefix + ":" + seed.Suffix;

                // 编号列现在 50 字符：超长说明这条种子前缀拼得太长，跳过并记日志，别让整段补齐被打断
                var menuCode = seed.Code ?? seed.Prefix + "_" + seed.Suffix;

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

                    // 与系统菜单同款：编号不规范（历史手写行）时归一，避免不可见旧行把同码接口整体拦成 403。
                    added += NormalizeLegacyPlatButton(db, menus, existed, menuCode, permissionCode);

                    continue;
                }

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
                    // 同一口径见 MenuButtonDefaults：敏感按钮出厂隐藏界面入口，授权与接口不受影响。
                    IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode),
                    // 查询类按钮固定不记操作日志（与系统菜单同一规则，见 MenuLogRules）。
                    IsLogOperation = MenuLogRules.ShouldLog(permissionCode),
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
                        Path = "/sys/job",
                        AppCode = null,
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
                         || !string.IsNullOrEmpty(job.AppCode)
                         || !string.Equals(job.Path, "/sys/job", StringComparison.OrdinalIgnoreCase))
                {
                    // 定时任务改成后台内置网格（用户要求：要在底座里看到新建人/修改人）：
                    // Path 回到站内路由 /sys/job，AppCode 清空，不再打开「定时任务服务」的外部界面。
                    // 网格里的「立即执行 / 启用停用」由后端转调 JobHost 的接口，行为不变。
                    db.Updateable<SysMenu>()
                        .SetColumns(x => new SysMenu
                        {
                            MstId = ops.Id,
                            OrderNo = 1,
                            IsDeleted = false,
                            IsEnabled = true,
                            Path = "/sys/job",
                            AppCode = null
                        })
                        .Where(x => x.Id == job.Id)
                        .ExecuteCommand();
                    job.MstId = ops.Id;
                    job.OrderNo = 1;
                    job.IsDeleted = false;
                    job.Path = "/sys/job";
                    job.AppCode = null;
                    added++;
                }

                // 3) 任务执行日志改挂「日志管理」分组（用户要求：执行日志属于日志管理，不再占运维管理的位置）
                var logGroup = menus.FirstOrDefault(x => !x.IsDeleted
                                                       && string.Equals(x.Code, "log", StringComparison.OrdinalIgnoreCase)
                                                       && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                added += EnsureOpsTab(db, menus, ref nextId, logGroup?.Id ?? ops.Id, anchor.TenantId, "sys_job_log", "任务执行日志",
                    "/sys/job-log", "fa-solid fa-list-check", "查看定时任务每次执行的结果", 5);
                // 4) 在线用户
                added += EnsureOpsTab(db, menus, ref nextId, ops.Id, anchor.TenantId, "sys_online", "在线用户",
                    "/sys/online", "fa-solid fa-signal", "当前在线的用户与会话", 3);

                // 打印模板：后台网格维护元数据，操作列「设计」按票据跳到打印服务的独立设计界面
                added += EnsureOpsTab(db, menus, ref nextId, ops.Id, anchor.TenantId, "sys_print_template", "打印模板",
                    "/sys/print", "fa-solid fa-file-lines", "打印模板管理（.rtpf 正文在打印服务的网页设计器里编辑）", 5);
            }

            return added;
        }

        /// <summary>
        /// 运维管理下补一个页签（已存在则改挂/校正序号，软删行复活）
        /// </summary>
        private static int EnsureOpsTab(ISqlSugarClient db, List<SysMenu> menus, ref decimal nextId,
            decimal mstId, string? tenantId, string code, string name, string path, string icon, string description, decimal orderNo,
            string? appCode = null)
        {
            var existed = menus.FirstOrDefault(x => !x.IsDeleted
                                                    && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)
                                                    && string.Equals(x.TenantId ?? string.Empty, tenantId ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            if (existed is not null)
            {
                if (existed.MstId == mstId && existed.OrderNo == orderNo
                    && string.Equals(existed.AppCode ?? string.Empty, appCode ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                db.Updateable<SysMenu>()
                    .SetColumns(x => new SysMenu { MstId = mstId, OrderNo = orderNo, AppCode = appCode })
                    .Where(x => x.Id == existed.Id)
                    .ExecuteCommand();
                existed.MstId = mstId;
                existed.OrderNo = orderNo;
                existed.AppCode = appCode;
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
                AppCode = appCode,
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
        /// 补建「打印日志」页签：挂在「日志管理」（log）分组下，老库升级用。
        /// </summary>
        private static int EnsureSysPrintLogMenu(ISqlSugarClient db, List<SysMenu> menus)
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
                                                        && string.Equals(x.Code, "sys_print_log", StringComparison.OrdinalIgnoreCase)
                                                        && string.Equals(x.TenantId ?? string.Empty, tenantId, StringComparison.OrdinalIgnoreCase));
                if (existed is not null)
                {
                    // 老库：原来挂在「运维管理」第 6 位，这里一次性改挂到日志分组第 4 位
                    if (existed.MstId != group.Id || existed.OrderNo != 4m)
                    {
                        db.Updateable<SysMenu>()
                          .SetColumns(x => new SysMenu { MstId = group.Id, OrderNo = 4m })
                          .Where(x => x.Id == existed.Id)
                          .ExecuteCommand();
                        existed.MstId = group.Id;
                        existed.OrderNo = 4m;
                        added++;
                    }

                    continue;
                }

                var row = new SysMenu
                {
                    Id = nextId++,
                    MstId = group.Id,
                    Code = "sys_print_log",
                    Name = "打印日志",
                    Icon = "fa-solid fa-clock-rotate-left",
                    Type = SysMenuEnum.Tab,
                    Path = "/sys/print-log",
                    Description = "打印任务的调用、认领、打印与取消记录",
                    IsVisible = true,
                    IsEnabled = true,
                    IsCustom = false,
                    OrderNo = 4m,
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
        /// 退役「运维管理 → 打印服务」：打印服务改成独立站点后，后台不再需要这个 iframe 入口（打印模板页签保留）。
        /// 页签与其按钮行按软删处理（角色的授权行留在库里，菜单已不可见，不会影响现有权限判定）。
        /// </summary>
        private static int RetirePrintServiceMenus(ISqlSugarClient db, List<SysMenu> menus)
        {
            var retired = menus
                .Where(x => !x.IsDeleted
                            && string.Equals(x.Code, "sys_print", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (retired.Count == 0)
            {
                return 0;
            }

            var retiredIds = retired.Select(x => x.Id).ToList();
            var rows = retired
                .Concat(menus.Where(x => !x.IsDeleted
                                         && !retiredIds.Contains(x.Id)
                                         && retiredIds.Contains(x.MstId)))
                .GroupBy(x => x.Id)
                .Select(g => g.First())
                .ToList();
            var ids = rows.Select(x => x.Id).ToList();

            db.Updateable<SysMenu>()
              .SetColumns(x => new SysMenu { IsDeleted = true })
              .Where(x => ids.Contains(x.Id))
              .ExecuteCommand();

            foreach (var row in rows)
            {
                row.IsDeleted = true;
            }

            LogSaveHelper.LogSysData($"退役后台打印服务菜单（打印服务入口）{rows.Count} 行，含按钮：{string.Join("、", rows.Select(x => x.Code))}", "DBInit");
            return rows.Count;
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
        /// 补建平台管理端「流水号规则」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 维护的是**平台自己**（PLATFORM）的号码规则——平台侧也有取号场景（如平台接口令牌编码 SYS_API_TOKEN）。
        /// 页签 <c>plat_number_rule</c>（/plat/number-rule）挂在「平台管理」下，按钮权限码
        /// <c>plat_number_rule:list/add/upd/del/preview/generate</c> 由 <see cref="PlatformPermissionSeeds"/> 统一补齐。
        /// 与「基础数据 → 流水号规则」（<c>plat_basedata_number</c>，维护模板租户 BASEDATA、码 <c>sys_number_rule:*</c>）
        /// 是两套数据、两套权限码，别合并——合并后就没法「基础数据可改、平台自己只读」这类分工。
        /// </remarks>
        private static int EnsurePlatNumberRuleMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_number_rule", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_number_rule",
                Name = "流水号规则",
                Icon = "fa-solid fa-hashtag",
                Type = SysMenuEnum.Tab,
                Path = "/plat/number-rule",
                Description = "维护平台自己的流水号规则（租户编码 PLATFORM），模板租户的规则在「基础数据 → 流水号规则」",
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
        /// 补建平台管理端「流水号日志」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 挂在顶层「日志管理」（<c>plat_log</c>）分组下，紧跟任务执行日志之后；只显示平台自己（PLATFORM）的取号记录，
        /// 按钮权限码 <c>plat_number_log:list/del</c> 由 <see cref="PlatformPermissionSeeds"/> 统一补齐。
        /// 本函数必须跑在 <see cref="EnsurePlatLogGroupMenu"/> 之后（分组行由它建/兜底）。
        /// </remarks>
        private static int EnsurePlatNumberLogMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var group = menus.FirstOrDefault(x => !x.IsDeleted
                                                 && x.MstId == 0
                                                 && string.Equals(x.Code, "plat_log", StringComparison.OrdinalIgnoreCase));
            if (group is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_number_log", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == group.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = group.Id,
                Code = "plat_number_log",
                Name = "流水号日志",
                Icon = "fa-solid fa-list-ol",
                Type = SysMenuEnum.Tab,
                Path = "/plat/number-log",
                Description = "平台自己生成的流水号记录（规则编码 / 起始号码 / 结束号码 / 生成数量）",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = orderNo,
                CreatedId = 1,
                TenantId = group.TenantId,
                OrgId = 0,
            }).ExecuteCommand();

            return 1;
        }

        /// <summary>
        /// 补建平台管理端「联表查询演示」页签（老库升级用：InitPlatMenu 只在首次初始化时执行）。
        /// </summary>
        /// <remarks>
        /// 需求 5 的样板页：演示列设置如何配置「接口返回的联表字段」（UiJoinDemo/List 返回 tenantName / orgName）。
        /// 按钮权限码 <c>ui_join_demo:list</c> 由 <see cref="PlatformPermissionSeeds"/> 统一补齐。
        /// </remarks>
        private static int EnsurePlatJoinDemoMenu(ISqlSugarClient db)
        {
            var menus = db.Queryable<PlatMenu>().ToList();
            var parent = menus.FirstOrDefault(x => !x.IsDeleted && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase));
            if (parent is null
                || menus.Any(x => !x.IsDeleted && string.Equals(x.Code, "plat_join_demo", StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            var orderNo = menus.Where(x => x.MstId == parent.Id).Select(x => x.OrderNo).DefaultIfEmpty(0m).Max() + 1;
            db.Insertable(new PlatMenu
            {
                Id = GetNextMenuId(db, "plat_menu"),
                MstId = parent.Id,
                Code = "plat_join_demo",
                Name = "联表查询演示",
                Icon = "fa-solid fa-table-columns",
                Type = SysMenuEnum.Tab,
                Path = "/plat/join-demo",
                Description = "演示列设置配置接口返回的联表字段（用户 + 租户名称 + 组织名称）",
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
        /// 再加一个「平台令牌日志」页签（/plat/log-api），按钮权限码是 plat_api_access_log:list/del（控制器口径）。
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

            // 任务执行日志跟着租户侧一起归到「日志管理」（原来挂在「平台管理 → 运维管理」下）
            var jobLog = menus.FirstOrDefault(x => !x.IsDeleted
                                                  && string.Equals(x.Code, "plat_ops_job_log", StringComparison.OrdinalIgnoreCase));
            if (jobLog is not null && (jobLog.MstId != group.Id || jobLog.OrderNo != 3m))
            {
                db.Updateable<PlatMenu>()
                  .SetColumns(x => new PlatMenu { MstId = group.Id, OrderNo = 3m })
                  .Where(x => x.Id == jobLog.Id)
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
