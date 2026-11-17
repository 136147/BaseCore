-- =============================================================================
-- BaseCore 报表服务：行级 / 列级权限规则列
-- 方言：PostgreSQL
--
-- 说明：
--   1. 两列都是 JSON 数组，由 CodeFirst（Ensure 模式）自动补列；本脚本是手工部署/
--      Migrate 模式的兜底，ALTER TABLE ... IF NOT EXISTS 幂等。
--   2. 行级规则（rowscopedef）：[{field,op,source,value}]，op 支持 eq/ne/contains/
--      notcontains/in/gt/ge/lt/le/empty/notempty，source 支持 const/userId/account/
--      tenantId/param:参数名。运行时在数据取回后过滤，规则解析不出来时 fail-closed。
--   3. 列级规则（columnscopedef）：[{field,permissionCode}]，当前用户没有该权限码时整列隐藏。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

ALTER TABLE sys_report ADD COLUMN IF NOT EXISTS rowscopedef text NULL;
ALTER TABLE sys_report ADD COLUMN IF NOT EXISTS columnscopedef text NULL;

COMMENT ON COLUMN sys_report.rowscopedef IS '行级权限规则（JSON 数组）';
COMMENT ON COLUMN sys_report.columnscopedef IS '列级权限规则（JSON 数组）';
