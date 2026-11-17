-- =============================================================================
-- BaseCore 报表服务：报表/看板分享链接（固定地址，匿名可看）
-- 方言：PostgreSQL
--
-- 说明：
--   1. 一个报表一条记录（唯一索引 tenantid + reportid）；令牌生成后固定不变，
--      「重置」只是换一个新令牌，老链接立即失效。
--   2. 匿名页 /s/{token} 通过 ReportShare 接口取数：令牌只解析出报表 Id 与归属租户，
--      不接受前端传报表编码/主键。
--   3. CodeFirst（Ensure 模式）会按实体上的 SugarIndex 自动建表建索引；本脚本是手工部署 /
--      Migrate 模式的兜底，CREATE ... IF NOT EXISTS 幂等。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_report_share (
    id             bigint        NOT NULL PRIMARY KEY,
    tenantid       varchar(20)   NULL,
    orgid          bigint        NOT NULL DEFAULT 0,
    reportid       bigint        NOT NULL,
    token          varchar(64)   NOT NULL,
    accesscount    int           NOT NULL DEFAULT 0,
    lastaccesstime timestamp     NULL,
    remark         varchar(200)  NULL,
    isdeleted      boolean       NOT NULL DEFAULT false,
    isenabled      boolean       NOT NULL DEFAULT true,
    createdid      bigint        NULL,
    updatedid      bigint        NULL,
    createdtime    timestamp     NULL,
    updatedtime    timestamp     NULL,
    att1           varchar(500)  NULL,
    att2           varchar(500)  NULL,
    att3           varchar(500)  NULL,
    num1           numeric(18,4) NULL,
    num2           numeric(18,4) NULL,
    num3           numeric(18,4) NULL,
    date1          timestamp     NULL,
    date2          timestamp     NULL,
    date3          timestamp     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_report_share_report
    ON sys_report_share (tenantid, reportid);

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_report_share_token
    ON sys_report_share (token);

COMMENT ON TABLE sys_report_share IS '报表/看板分享链接（固定地址，匿名可看）';
COMMENT ON COLUMN sys_report_share.reportid IS '报表 Id（SYS_REPORT）';
COMMENT ON COLUMN sys_report_share.token IS '分享令牌（url-safe，/s/{token}；重置=换新令牌）';
COMMENT ON COLUMN sys_report_share.accesscount IS '访问次数';
COMMENT ON COLUMN sys_report_share.lastaccesstime IS '最近访问时间';
COMMENT ON COLUMN sys_report_share.remark IS '备注';

-- 「图表(1)」「类 Excel(3)」两种报表布局都已取消（2026-11），枚举按「0 表格 / 1 画布」顺序重编：
-- 原来的「画布 = 2」收敛成 1，字典里那两个死选项删掉、「画布」的 value 一并改成 1。
-- 与 DBInit 启动期的一次性迁移同口径（那边靠 SYS_CONFIG 的 sys.reportLayout 标记只跑一次，避免把画布当图表删掉），
-- 这里给 Migrate 模式的部署兜一层。
UPDATE sys_report SET layoutmode = 1 WHERE layoutmode = 2;

DELETE FROM sys_param
 WHERE code NOT IN ('Table', 'Canvas')
   AND mstid IN (SELECT id FROM sys_param_type WHERE UPPER(code) = 'REPORT_LAYOUT_MODE');

UPDATE sys_param SET value = '1'
 WHERE code = 'Canvas' AND value <> '1'
   AND mstid IN (SELECT id FROM sys_param_type WHERE UPPER(code) = 'REPORT_LAYOUT_MODE');
