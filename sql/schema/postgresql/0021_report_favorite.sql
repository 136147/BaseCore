-- =============================================================================
-- BaseCore 报表服务：报表收藏（个人维度）
-- 方言：PostgreSQL
--
-- 说明：
--   1. 一人一报表一条（软删行仍占唯一索引），收藏/取消收藏走同一行复活。
--   2. CodeFirst（Ensure 模式）会按实体上的 SugarIndex 自动建索引；本脚本是
--      手工部署 / Migrate 模式的兜底，CREATE INDEX IF NOT EXISTS 幂等。
--   3. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_report_favorite (
    id            bigint        NOT NULL PRIMARY KEY,
    tenantid      varchar(20)   NULL,
    orgid         bigint        NOT NULL DEFAULT 0,
    reportid      bigint        NOT NULL,
    userid        bigint        NOT NULL,
    sortno        int           NOT NULL DEFAULT 0,
    isdeleted     boolean       NOT NULL DEFAULT false,
    isenabled     boolean       NOT NULL DEFAULT true,
    createdid     bigint        NULL,
    updatedid     bigint        NULL,
    createdtime   timestamp     NULL,
    updatedtime   timestamp     NULL,
    att1          varchar(500)  NULL,
    att2          varchar(500)  NULL,
    att3          varchar(500)  NULL,
    num1          numeric(18,4) NULL,
    num2          numeric(18,4) NULL,
    num3          numeric(18,4) NULL,
    date1         timestamp     NULL,
    date2         timestamp     NULL,
    date3         timestamp     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_report_favorite_user_report
    ON sys_report_favorite (tenantid, userid, reportid);

CREATE INDEX IF NOT EXISTS index_sys_report_favorite_createdtime
    ON sys_report_favorite (createdtime DESC);

COMMENT ON TABLE sys_report_favorite IS '报表收藏';
COMMENT ON COLUMN sys_report_favorite.reportid IS '报表主键';
COMMENT ON COLUMN sys_report_favorite.userid IS '收藏人用户主键';
COMMENT ON COLUMN sys_report_favorite.sortno IS '排序号';
