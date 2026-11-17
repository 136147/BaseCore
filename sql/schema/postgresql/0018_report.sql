-- =============================================================================
-- BaseCore 报表服务：数据集（SQL / 外部库 / HTTP）与报表定义
-- 方言：PostgreSQL（其他库请按方言改写类型：text→nvarchar(max)、boolean→bit 等）
--
-- 说明：
--   1. 正常情况下两张表由 CodeFirst 自动创建（DBInit.cs 的 incrementalEntity 数组已包含
--      SysReportDataset / SysReport），本脚本是「建库模式 = Migrate」或手工部署时的兜底，
--      全部语句幂等。
--   2. 数据集 SQL 只允许单条 SELECT/WITH，服务层执行时开只读事务并强制行数上限；
--      HTTP 数据集的认证密钥加密后存 apisecret，任何读接口都不回传。
--   3. 报表的列/图表/画布/参数定义都是 JSON（text），随迭代扩展不需要改表结构；
--      发布后由服务层往 sys_menu / plat_menu 写页签行，菜单 Id 记在 sys_report.menuid。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256，
--      改历史文件会导致启动直接失败。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_report_dataset (
    id               bigint        NOT NULL,
    code             varchar(20)   NOT NULL,
    name             varchar(20)   NOT NULL,
    datasettype      integer       NOT NULL DEFAULT 0,
    datasourceid     bigint        NULL,
    sqltext          text          NULL,
    apiconfig        text          NULL,
    apisecret        varchar(1000) NULL,
    paramdef         text          NULL,
    fielddef         text          NULL,
    rowlimit         integer       NOT NULL DEFAULT 1000,
    timeoutseconds   integer       NOT NULL DEFAULT 30,
    crosstenant      boolean       NOT NULL DEFAULT false,
    cacheseconds     integer       NOT NULL DEFAULT 0,
    remark           varchar(500)  NULL,
    tenantid         varchar(50)   NULL,
    orgid            bigint        NOT NULL DEFAULT 0,
    isdeleted        boolean       NOT NULL DEFAULT false,
    isenabled        boolean       NOT NULL DEFAULT true,
    createdid        bigint        NULL,
    updatedid        bigint        NULL,
    createdtime      timestamp     NULL,
    updatedtime      timestamp     NULL,
    att1             text          NULL,
    att2             text          NULL,
    att3             text          NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp     NULL,
    date2            timestamp     NULL,
    date3            timestamp     NULL,
    CONSTRAINT pk_sys_report_dataset PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_sys_report_dataset_code ON sys_report_dataset (code, tenantid);

CREATE TABLE IF NOT EXISTS sys_report (
    id               bigint        NOT NULL,
    code             varchar(20)   NOT NULL,
    name             varchar(20)   NOT NULL,
    category         varchar(50)   NULL,
    datasetid        bigint        NOT NULL DEFAULT 0,
    layoutmode       integer       NOT NULL DEFAULT 0,
    columndef        text          NULL,
    chartdef         text          NULL,
    canvasdef        text          NULL,
    paramdef         text          NULL,
    pagesize         integer       NOT NULL DEFAULT 50,
    papersize        varchar(20)   NULL,
    orientation      varchar(20)   NULL,
    printtemplateid  bigint        NULL,
    crosstenant      boolean       NOT NULL DEFAULT false,
    menuid           bigint        NULL,
    remark           varchar(500)  NULL,
    tenantid         varchar(50)   NULL,
    orgid            bigint        NOT NULL DEFAULT 0,
    isdeleted        boolean       NOT NULL DEFAULT false,
    isenabled        boolean       NOT NULL DEFAULT true,
    createdid        bigint        NULL,
    updatedid        bigint        NULL,
    createdtime      timestamp     NULL,
    updatedtime      timestamp     NULL,
    att1             text          NULL,
    att2             text          NULL,
    att3             text          NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp     NULL,
    date2            timestamp     NULL,
    date3            timestamp     NULL,
    CONSTRAINT pk_sys_report PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_sys_report_code ON sys_report (code, tenantid);

-- 报表明细按数据集反查（数据集被引用时不允许删除）
CREATE INDEX IF NOT EXISTS ix_sys_report_datasetid ON sys_report (datasetid, tenantid);

COMMENT ON TABLE sys_report_dataset IS '报表数据集（本地 SQL / 外部库 SQL / HTTP API）';
COMMENT ON COLUMN sys_report_dataset.datasettype IS '0 本地库 SQL / 1 外部库 SQL / 2 HTTP API';
COMMENT ON COLUMN sys_report_dataset.sqltext IS 'SQL 语句（只允许单条 SELECT/WITH，参数用 @name 绑定）';
COMMENT ON COLUMN sys_report_dataset.apiconfig IS 'HTTP 配置（JSON：url/method/headers/body/authType/dataPath/fieldMap）';
COMMENT ON COLUMN sys_report_dataset.apisecret IS 'HTTP 认证密钥（AES 密文，永不回传）';
COMMENT ON COLUMN sys_report_dataset.crosstenant IS '是否允许平台跨租户取数（需 plat_report:cross_tenant）';

COMMENT ON TABLE sys_report IS '报表定义（引用数据集 + 展示定义）';
COMMENT ON COLUMN sys_report.layoutmode IS '0 表格 / 1 图表 / 2 画布';
COMMENT ON COLUMN sys_report.canvasdef IS '画布定义（JSON：{canvas:{...},components:[...]}）';
COMMENT ON COLUMN sys_report.menuid IS '发布后落的菜单 Id；为空表示未发布';
