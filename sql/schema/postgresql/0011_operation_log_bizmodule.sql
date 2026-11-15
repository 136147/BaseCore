-- 0011：操作日志补「业务模块」列
--
-- 背景：SYS_OPERATION_LOG 的「模块」列只能按控制器名推导，垃圾站（/api/UiRecycle/*）被所有网格页共用，
-- 日志里只剩「UiRecycle / 垃圾站」，看不出这次恢复或永久删除是从哪个菜单页面做的。
-- 现在前端把「当前菜单里配置的名称」随请求放在请求头 X-Op-BizModule 里（UiApiClient），
-- 由 OperationLogFilter 落到 BIZMODULE 列。
--
-- 正常升级由 DBInit.cs 的自愈段（EnsureNullableVarcharColumn("sys_operation_log","bizmodule",100)）补齐，
-- 本脚本只用于 Migrate 模式或手工部署兜底；列可空，存量行不受影响（旧日志没有业务模块）。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里记录的 SHA256），新增改动一律追加新文件。

ALTER TABLE sys_operation_log ADD COLUMN IF NOT EXISTS bizmodule varchar(100) NULL;

COMMENT ON COLUMN sys_operation_log.bizmodule IS '业务模块（前端回传的当前菜单名称）';
