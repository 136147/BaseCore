-- 0012：应用配置补「主页路径」列
--
-- 背景：外部应用（打印服务 5399 / 任务调度 5299）的登录页只把「应用编码」带到后台登录页
-- （/admin/login?app=printhost、?app=jobhost）。登录成功后后台按 SYS_APP 解析出应用地址并签一张
-- 一次性票据，再 302 到「应用地址 + 本列」，所以「登录后进哪个页面」由这一列决定：
--   printhost → /print（打印模板）
--   jobhost   → /jobs（任务列表）
-- 留空 = 站点根 /；改主页只改这一格，不用动前端脚本或 appsettings。
--
-- 正常升级由 DBInit.cs 的自愈段（EnsureNullableVarcharColumn("sys_app","homepage",300) +
-- BackfillAppHomePath）补齐，本脚本只用于 Migrate 模式或手工部署兜底；列可空，存量行不受影响。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里记录的 SHA256），新增改动一律追加新文件。

ALTER TABLE sys_app ADD COLUMN IF NOT EXISTS homepage varchar(300) NULL;

COMMENT ON COLUMN sys_app.homepage IS '主页路径（应用编码直进时跳转的站内页面，如 /print、/jobs；空=站点根）';
