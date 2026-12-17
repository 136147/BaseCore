-- =============================================================================
-- BaseCore 租户：增加「所属物料行业」
-- 方言：PostgreSQL
--
-- 说明：
--   1. 租户主表增加 MATERIALINDUSTRYCODE（可空 varchar(50)），存公共数据里物料行业的 Code
--      （PLAT_MATERIAL_INDUSTRY.CODE，如 TCM 中医药 / EL 电子装配），不是行业主键。
--   2. 语义是「租户用公共物料信息时的默认过滤行业」：一个租户一个主行业，空 = 未指定（不筛）。
--      它是筛选条件，不是数据隔离——租户仍可查其它行业的公共物料。
--   3. 存量行保持 NULL（未指定），不按名字猜行业、不回填。
--   4. CodeFirst（Ensure 模式）会按实体自动补列；本脚本是手工部署 / Migrate 模式的兜底，
--      ADD COLUMN IF NOT EXISTS 幂等。DBInit 启动期还有 EnsureNullableVarcharColumn 自愈。
--   5. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

ALTER TABLE sys_tenant
    ADD COLUMN IF NOT EXISTS materialindustrycode varchar(50);

COMMENT ON COLUMN sys_tenant.materialindustrycode IS '所属物料行业编码（PLAT_MATERIAL_INDUSTRY.CODE，空=未指定）';
