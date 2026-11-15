-- 0014：菜单编码列 SYS_MENU.Code / PLAT_MENU.Code 由 varchar(20) 加宽到 varchar(50)
--
-- 背景：按钮编号是「{权限码前缀}_{list|add|upd|del}」拼出来的，前缀长一点（如 sys_operation_log）
-- 拼上后缀就超过 20 个字符，插入直接报 `22001: value too long for type character varying(20)`。
-- 之前为了绕开这个限制，菜单/页面/后端权限码被迫统一用短编码（sys_op_log、plat_api_log…），
-- 后端还要在 JwtHandler.CustomActionPermissions 里逐条映射回短码。列宽放宽后这类「为长度妥协」的
-- 新命名不再必要（存量按钮编码保持不变，改名会牵动已授权数据）。
--
-- 正常升级由 DBInit.cs 的自愈段（EnsureVarcharColumnLength("sys_menu"/"plat_menu","code",50)）处理：
-- 幂等、只加宽不收窄，宽度已够时什么都不做。本脚本只用于 Migrate 模式或手工部署兜底。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里记录的 SHA256），新增改动一律追加新文件。
--
-- PostgreSQL 的 ALTER COLUMN TYPE 不会丢可空性/默认值/索引，存量数据不受影响（20 → 50 是放宽，不会截断）。

ALTER TABLE sys_menu ALTER COLUMN code TYPE varchar(50);

ALTER TABLE plat_menu ALTER COLUMN code TYPE varchar(50);
