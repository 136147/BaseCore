-- =============================================================================
-- BaseCore 平台公共数据：物料分类增加「备注」
-- 方言：PostgreSQL
--
-- 说明：
--   1. 物料分类列表页一直有「备注」列，实体里却从来没有这个字段——格子里永远是空的，
--      新增/编辑弹窗也没地方填。本次把「备注」补成真正的列（可空 varchar(200)），
--      与物料主数据 PLAT_MATERIAL.REMARK 保持同一口径（宽度 200）。
--   2. 存量行保持 NULL（没填过就是没填过），不需要回填默认值。
--   3. CodeFirst（Ensure 模式）会按实体自动补列；本脚本是手工部署 / Migrate 模式的兜底，
--      ADD COLUMN IF NOT EXISTS 幂等。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

ALTER TABLE plat_material_category
    ADD COLUMN IF NOT EXISTS remark varchar(200);

COMMENT ON COLUMN plat_material_category.remark IS '备注';
