-- =============================================================================
-- BaseCore 平台公共数据：物料主数据增加「物料等级」
-- 方言：PostgreSQL
--
-- 说明：
--   1. 物料等级是 ABC 分类（0 未分级 / 1 A 类 / 2 B 类 / 3 C 类），数字枚举，
--      字典编码 MATERIAL_GRADE，页面列规格写 dict:MATERIAL_GRADE。
--   2. 存量行一律落 0（未分级）：老的物料没有分级信息，硬塞一个 A/B/C 是编出来的数据。
--   3. 同批还删了「品牌 / 厂商」「条码」两个字段——只从实体与界面上移除，
--      列本身保留（DDL 删列会丢历史数据，且 CodeFirst 也不会收窄已有表），所以这里不用 DROP。
--   4. CodeFirst（Ensure 模式）会按实体自动补列；本脚本是手工部署 / Migrate 模式的兜底，
--      ADD COLUMN IF NOT EXISTS 幂等。
--   5. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

ALTER TABLE plat_material
    ADD COLUMN IF NOT EXISTS grade integer NOT NULL DEFAULT 0;

COMMENT ON COLUMN plat_material.grade IS '物料等级（ABC 分类）：0 未分级 / 1 A 类（高价值关键） / 2 B 类（中等价值） / 3 C 类（低值通用）';
