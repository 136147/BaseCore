-- =============================================================================
-- BaseCore 报表服务：报表组件库（看板设计器的可复用组件模板）
-- 方言：PostgreSQL
--
-- 说明：
--   1. 组件只存模板（类型 + Props JSON + 默认宽高），画布上的位置属于具体报表的 CanvasDef。
--   2. CodeFirst（Ensure 模式）会按实体上的 SugarIndex 自动建索引；本脚本是手工部署 /
--      Migrate 模式的兜底，CREATE INDEX IF NOT EXISTS 幂等。
--   3. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_report_component (
    id            bigint        NOT NULL PRIMARY KEY,
    tenantid      varchar(20)   NULL,
    orgid         bigint        NOT NULL DEFAULT 0,
    code          varchar(20)   NOT NULL,
    name          varchar(20)   NOT NULL,
    componenttype int           NOT NULL DEFAULT 0,
    props         text          NULL,
    width         int           NULL,
    height        int           NULL,
    sortno        int           NOT NULL DEFAULT 0,
    remark        varchar(200)  NULL,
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

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_report_component_code
    ON sys_report_component (code, tenantid);

CREATE INDEX IF NOT EXISTS index_sys_report_component_type
    ON sys_report_component (tenantid, componenttype);

COMMENT ON TABLE sys_report_component IS '报表组件库（看板可复用组件模板）';
COMMENT ON COLUMN sys_report_component.code IS '组件编码';
COMMENT ON COLUMN sys_report_component.name IS '组件名称';
COMMENT ON COLUMN sys_report_component.componenttype IS '组件类型：0 文本 / 1 表格 / 2 图表 / 3 参数 / 4 图片 / 5 分隔线';
COMMENT ON COLUMN sys_report_component.props IS '组件属性 JSON（ReportCanvasSpec.Components[].Props）';
COMMENT ON COLUMN sys_report_component.width IS '默认宽度（像素）';
COMMENT ON COLUMN sys_report_component.height IS '默认高度（像素）';
COMMENT ON COLUMN sys_report_component.sortno IS '排序号';
